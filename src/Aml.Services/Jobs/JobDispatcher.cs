using Aml.Services.Ports;

namespace Aml.Services.Jobs;

public sealed record BatchOptions
{
    public int MaxWorkers { get; init; } = 32;
    public int MaxAttempts { get; init; } = 3;
    public TimeSpan Timeout { get; init; } = TimeSpan.FromMinutes(2);
    public TimeSpan Lease { get; init; } = TimeSpan.FromMinutes(5);
    public TimeSpan RetryDelay { get; init; } = TimeSpan.FromSeconds(10);
    public TimeSpan PollInterval { get; init; } = TimeSpan.FromSeconds(2);

    public int MaxReleases { get; init; } = 5;

    public TimeSpan ShutdownTimeout { get; init; } = TimeSpan.FromMinutes(2.5);

    public void Validate()
    {
        if (MaxWorkers < 1 || MaxAttempts < 1 || MaxReleases < 0)
            throw new InvalidOperationException("Batch:MaxWorkers and Batch:MaxAttempts must be at least 1, Batch:MaxReleases at least 0.");
        if (Timeout <= TimeSpan.Zero || Timeout >= Lease)
            throw new InvalidOperationException("Batch:Timeout must be above zero and below Batch:Lease.");
        if (RetryDelay < TimeSpan.Zero || PollInterval <= TimeSpan.Zero || ShutdownTimeout <= Timeout)
            throw new InvalidOperationException("Batch:RetryDelay must not be negative, Batch:PollInterval must be above zero and Batch:ShutdownTimeout above Batch:Timeout.");
    }
}

[System.Diagnostics.CodeAnalysis.SuppressMessage("Design", "CA1001", Justification = "The slot semaphore holds no handle and must outlive a drain that overruns the host's shutdown timeout.")]
public sealed class JobDispatcher
{
    private readonly IJobStore _queue;
    private readonly BatchOptions _options;
    private readonly TimeProvider _clock;
    private readonly Dictionary<string, IJobHandler> _handlers;
    private readonly SemaphoreSlim _slots;
    private readonly JobOutcomeRecorder _outcomes;

    [System.Diagnostics.CodeAnalysis.SuppressMessage("Design", "AML0023", Justification = "Injected: the queue, its options, the clock and the handlers")]
    public JobDispatcher(IJobStore queue, BatchOptions options, TimeProvider clock, params IEnumerable<IJobHandler> handlers)
    {
        (_queue, _options, _clock) = (queue, options, clock);
        _handlers = handlers.ToDictionary(h => h.JobType, StringComparer.Ordinal);
        _slots = new(options.MaxWorkers, options.MaxWorkers);
        _outcomes = new(queue, options, clock);
    }

    private static string NewLeaseOwner() => $"{Environment.MachineName}:{Guid.NewGuid():N}";

    public Action<string>? Warn { get => _outcomes.Warn; set => _outcomes.Warn = value; }

    public async Task<int> FillAsync(CancellationToken ct) => (await StartAsync(ct).ConfigureAwait(false)).Count;

    public async Task DrainAsync(CancellationToken ct)
    {
        for (var taken = 0; taken < _options.MaxWorkers; taken++) await _slots.WaitAsync(ct).ConfigureAwait(false);
        _slots.Release(_options.MaxWorkers);
    }

    private async Task<IReadOnlyList<Task>> StartAsync(CancellationToken ct)
    {
        using var replayable = WriteDurability.Replayable();
        var free = await TakeEveryFreeSlotAsync(ct).ConfigureAwait(false);
        IReadOnlyList<ClaimedJob> jobs;
        try
        {
            jobs = await ReclaimAndClaimAsync(free, ct).ConfigureAwait(false);
        }
        catch
        {
            _slots.Release(free);
            throw;
        }
        if (jobs.Count < free) _slots.Release(free - jobs.Count);
        return jobs.Select(j => Task.Run(() => RunInSlotAsync(j, ct), CancellationToken.None)).ToList();
    }

    private async Task<IReadOnlyList<ClaimedJob>> ReclaimAndClaimAsync(int free, CancellationToken ct)
    {
        var now = _clock.GetUtcNow();
        var (reclaimed, deadLettered) = await _queue.ReclaimExpiredAsync(_options.MaxAttempts, now, now + _options.RetryDelay, ct).ConfigureAwait(false);
        ReportReclaimed(reclaimed, deadLettered);
        await UpkeepAsync(ct).ConfigureAwait(false);
        var jobs = await _queue.ClaimAsync(NewLeaseOwner(), free, new LeaseTerm(now, now + _options.Lease), CancellationToken.None).ConfigureAwait(false);
        foreach (var job in jobs) JobTelemetry.JobWait.Record((long)(now - job.DueAt).TotalSeconds);
        return jobs;
    }

    private void ReportReclaimed(int reclaimed, int deadLettered)
    {
        if (reclaimed + deadLettered > 0)
            Warn?.Invoke($"{reclaimed + deadLettered} job(s) whose worker stopped without a word were reclaimed ({JobOutcome.LeaseExpired})");
        if (reclaimed > 0) JobTelemetry.Ended("RECLAIMED", reclaimed);
        if (deadLettered > 0) JobTelemetry.Failed(JobOutcome.LeaseExpired, deadLetter: true, deadLettered);
    }

    private async Task UpkeepAsync(CancellationToken ct)
    {
        foreach (var handler in _handlers.Values)
            WarnIfAny(await handler.UpkeepAsync(ct).ConfigureAwait(false));
    }

    private void WarnIfAny(string? warning)
    {
        if (warning is not null) Warn?.Invoke(warning);
    }

    private async Task<int> TakeEveryFreeSlotAsync(CancellationToken ct)
    {
        await _slots.WaitAsync(ct).ConfigureAwait(false);
        var free = 1;
        while (_slots.Wait(0, CancellationToken.None)) free++;
        return free;
    }

    private async Task RunInSlotAsync(ClaimedJob job, CancellationToken ct)
    {
        try
        {
            await RunAsync(job, ct).ConfigureAwait(false);
        }
#pragma warning disable CA1031
        catch (Exception e)
#pragma warning restore CA1031
        {
            Warn?.Invoke($"Job {job.JobId}: outcome not recorded ({e.GetType().Name}); it returns to the queue when its lease expires");
        }
        finally
        {
            _slots.Release();
        }
    }

    private Task RunAsync(ClaimedJob job, CancellationToken ct)
    {
        if (_handlers.TryGetValue(job.JobType, out var handler)) return RunGuardedAsync(job, handler, ct);
        return _outcomes.RefuseAsync(job, JobTypes.All.Contains(job.JobType) ? JobOutcome.JobNotOnThisHost : JobOutcome.InvalidPayload);
    }

    private async Task RunGuardedAsync(ClaimedJob job, IJobHandler handler, CancellationToken ct)
    {
        var due = _clock.GetUtcNow() + _options.Timeout;
        using var deadline = new CancellationTokenSource(_options.Timeout, _clock);
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(ct, deadline.Token);
        JobOutcome outcome;
        try
        {
            var attempt = new JobAttempt(job.JobId, job.Payload, job.AttemptCount >= _options.MaxAttempts, due, () => _outcomes.RenewLeaseBeforeWriteAsync(job, ct), job.Lease.Owner);
            outcome = await handler.RunAsync(attempt, linked.Token).ConfigureAwait(false);
        }
#pragma warning disable CA1031
        catch (Exception e) when (ct.IsCancellationRequested && IsCancellation(e))
#pragma warning restore CA1031
        {
            await _outcomes.ReleaseAsync(job).ConfigureAwait(false);
            return;
        }
#pragma warning disable CA1031
        catch (Exception e)
#pragma warning restore CA1031
        {
            outcome = _outcomes.FailureOutcome(job, handler, ct.IsCancellationRequested ? FirstNotCancelled(e) : e);
        }
        await _outcomes.RecordAsync(job, handler, outcome).ConfigureAwait(false);
    }

    private static bool IsCancellation(Exception? e) => e switch
    {
        null => false,
        OperationCanceledException => true,
        AggregateException a => a.InnerExceptions.Count > 0 && a.InnerExceptions.All(IsCancellation),
        _ => IsCancellation(e.InnerException),
    };

    private static Exception FirstNotCancelled(Exception e) =>
        e is AggregateException a ? a.Flatten().InnerExceptions.FirstOrDefault(i => !IsCancellation(i)) ?? e : e;
}

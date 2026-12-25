using Aml.Services.Ports;

namespace Aml.Services.Jobs;

public sealed record BatchOptions
{
    public int MaxWorkers { get; init; } = 32; // without the news and stage models an analysis is about 0.6 ms of CPU and the jobs mostly wait on commits, which group commit shares; with them see pipeline-api-and-batch.md (bounded workers)
    public int MaxAttempts { get; init; } = 3;
    public TimeSpan Timeout { get; init; } = TimeSpan.FromMinutes(2);
    public TimeSpan Lease { get; init; } = TimeSpan.FromMinutes(5);
    public TimeSpan RetryDelay { get; init; } = TimeSpan.FromSeconds(10);
    public TimeSpan PollInterval { get; init; } = TimeSpan.FromSeconds(2);

    /// <summary>Times the host may stop during one job and give its attempt back; past it, an interruption spends an attempt.</summary>
    public int MaxReleases { get; init; } = 5;

    /// <summary>Above Timeout, so an analysis under way can finish; the container's terminationGracePeriodSeconds must be
    /// longer still, or the jobs wait out their lease.</summary>
    public TimeSpan ShutdownTimeout { get; init; } = TimeSpan.FromMinutes(2.5);

    public void Validate()
    {
        if (MaxWorkers < 1 || MaxAttempts < 1 || MaxReleases < 0)
            throw new InvalidOperationException("Batch:MaxWorkers and Batch:MaxAttempts must be at least 1, Batch:MaxReleases at least 0.");
        // A job past its lease is reclaimed and run again while it still runs: the deadline must come first.
        if (Timeout <= TimeSpan.Zero || Timeout >= Lease)
            throw new InvalidOperationException("Batch:Timeout must be above zero and below Batch:Lease.");
        if (RetryDelay < TimeSpan.Zero || PollInterval <= TimeSpan.Zero || ShutdownTimeout <= Timeout)
            throw new InvalidOperationException("Batch:RetryDelay must not be negative, Batch:PollInterval must be above zero and Batch:ShutdownTimeout above Batch:Timeout.");
    }
}

/// <summary>The job dispatcher: a claimed job goes to the handler registered for its type (pipeline-api-and-batch.md#job-handlers).</summary>
[System.Diagnostics.CodeAnalysis.SuppressMessage("Design", "CA1001", Justification = "The slot semaphore holds no handle and must outlive a drain that overruns the host's shutdown timeout.")]
public sealed class JobDispatcher
{
    private readonly IJobStore _queue;
    private readonly BatchOptions _options;
    private readonly TimeProvider _clock;
    private readonly Dictionary<string, IJobHandler> _handlers;
    private readonly SemaphoreSlim _slots;
    private readonly JobOutcomeRecorder _outcomes;

    public JobDispatcher(IJobStore queue, BatchOptions options, TimeProvider clock, params IEnumerable<IJobHandler> handlers)
    {
        (_queue, _options, _clock) = (queue, options, clock);
        _handlers = handlers.ToDictionary(h => h.JobType, StringComparer.Ordinal);
        _slots = new(options.MaxWorkers, options.MaxWorkers);
        _outcomes = new(queue, options, clock, message => Warn?.Invoke(message));
    }

    // A new lease owner per claim: a job whose lease expired and that this process claims again is not the earlier attempt's.
    private static string NewLeaseOwner() => $"{Environment.MachineName}:{Guid.NewGuid():N}";

    public Action<string>? Warn { get; set; }

    public async Task<int> FillAsync(CancellationToken ct) => (await StartAsync(ct).ConfigureAwait(false)).Count;

    public async Task DrainAsync(CancellationToken ct)
    {
        for (var taken = 0; taken < _options.MaxWorkers; taken++) await _slots.WaitAsync(ct).ConfigureAwait(false);
        _slots.Release(_options.MaxWorkers);
    }

    // Every write of a job is replayable (decisions.md#application-persistence-and-batch): a lost write leaves the job queued
    // or leased, and it runs again. The task started for each job inherits the scope.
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
        // Task.Run: CPU-bound work and the store's synchronous calls would otherwise run jobs one by one; no token, or an unstarted job keeps its slot.
        return jobs.Select(j => Task.Run(() => RunInSlotAsync(j, ct), CancellationToken.None)).ToList();
    }

    private async Task<IReadOnlyList<ClaimedJob>> ReclaimAndClaimAsync(int free, CancellationToken ct)
    {
        var now = _clock.GetUtcNow();
        // A reclaimed job waits a retry delay: if it crashed its worker, the next one is not taken down at once with it.
        var (reclaimed, deadLettered) = await _queue.ReclaimExpiredAsync(_options.MaxAttempts, now, now + _options.RetryDelay, ct).ConfigureAwait(false);
        ReportReclaimed(reclaimed, deadLettered);
        await UpkeepAsync(ct).ConfigureAwait(false);
        // No token: a claim cancelled after its commit would leave jobs RUNNING with no task to run or release them.
        var jobs = await _queue.ClaimAsync(NewLeaseOwner(), free, now, now + _options.Lease, CancellationToken.None).ConfigureAwait(false);
        foreach (var job in jobs) JobTelemetry.JobWait.Record((long)(now - job.DueAt).TotalSeconds);
        return jobs;
    }

    private void ReportReclaimed(int reclaimed, int deadLettered)
    {
        if (reclaimed + deadLettered > 0)
            Warn?.Invoke($"{reclaimed + deadLettered} job(s) whose worker stopped without a word were reclaimed ({JobOutcome.LeaseExpired})");
        if (reclaimed > 0) JobTelemetry.JobAttempts.Add(reclaimed, new KeyValuePair<string, object?>("outcome", "RECLAIMED"));
        if (deadLettered > 0) JobTelemetry.JobAttempts.Add(deadLettered, new("outcome", "DEAD_LETTER"), new("error_code", JobOutcome.LeaseExpired));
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
#pragma warning disable CA1031 // a database hiccup while recording the outcome (or the release, on shutdown) must not stop the worker; the lease expires and the job is retried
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

    private Task RunAsync(ClaimedJob job, CancellationToken ct) =>
        _handlers.TryGetValue(job.JobType, out var handler) ? RunGuardedAsync(job, handler, ct)
        : _outcomes.RefuseAsync(job, JobTypes.All.Contains(job.JobType) ? JobOutcome.JobNotOnThisHost : JobOutcome.InvalidPayload);

    private async Task RunGuardedAsync(ClaimedJob job, IJobHandler handler, CancellationToken ct)
    {
        var due = _clock.GetUtcNow() + _options.Timeout;
        // The constructor, unlike CancelAfter, cancels at once for a zero timeout.
        using var deadline = new CancellationTokenSource(_options.Timeout, _clock);
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(ct, deadline.Token);
        JobOutcome outcome;
        try
        {
            var attempt = new JobAttempt(job.JobId, job.Payload, job.AttemptCount >= _options.MaxAttempts, due, () => _outcomes.RenewLeaseBeforeWriteAsync(job, ct), job.LeaseOwner);
            outcome = await handler.RunAsync(attempt, linked.Token).ConfigureAwait(false);
        }
#pragma warning disable CA1031 // a cancellation, or an error wrapping only cancellations, is taken as the stop (pipeline-api-and-batch.md#job-handlers)
        catch (Exception e) when (ct.IsCancellationRequested && IsCancellation(e))
#pragma warning restore CA1031
        {
            await _outcomes.ReleaseAsync(job).ConfigureAwait(false);
            return;
        }
#pragma warning disable CA1031 // failure isolation: one item's error must not stop the batch
        catch (Exception e)
#pragma warning restore CA1031
        {
            outcome = _outcomes.FailureOutcome(job, handler, ct.IsCancellationRequested ? FirstNotCancelled(e) : e);
        }
        // Outside the stop's catch: the completion write takes no token, so its failure is an attempt failed, never the stop.
        await _outcomes.RecordAsync(job, handler, outcome).ConfigureAwait(false);
    }

    private static bool IsCancellation(Exception? e) => e switch
    {
        null => false,
        OperationCanceledException => true,
        AggregateException a => a.InnerExceptions.Count > 0 && a.InnerExceptions.All(IsCancellation),
        _ => IsCancellation(e.InnerException),
    };

    // Only while stopping: an aggregate's cancellations are the stop's, so its first other inner (flattened) is what failed.
    private static Exception FirstNotCancelled(Exception e) =>
        e is AggregateException a ? a.Flatten().InnerExceptions.FirstOrDefault(i => !IsCancellation(i)) ?? e : e;
}

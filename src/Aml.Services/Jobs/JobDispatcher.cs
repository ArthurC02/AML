using Aml.Core.SharedKernel;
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

    [System.Diagnostics.CodeAnalysis.SuppressMessage("Design", "AML0023", Justification = "Injected: the queue, its options, the clock and the handlers")]
    public JobDispatcher(IJobStore queue, BatchOptions options, TimeProvider clock, params IEnumerable<IJobHandler> handlers)
    {
        (_queue, _options, _clock) = (queue, options, clock);
        _handlers = handlers.ToDictionary(h => h.JobType, StringComparer.Ordinal);
        _slots = new(options.MaxWorkers, options.MaxWorkers);
    }

    private static string NewLeaseOwner() => $"{Environment.MachineName}:{Guid.NewGuid():N}";

    public Action<string>? Warn { get; set; }

    public async Task DrainAsync()
    {
        for (var taken = 0; taken < _options.MaxWorkers; taken++) await _slots.WaitAsync(CancellationToken.None).ConfigureAwait(false);
        _slots.Release(_options.MaxWorkers);
    }

    public async Task<int> FillAsync(CancellationToken ct)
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
        foreach (var job in jobs) _ = Task.Run(() => RunAsync(job, ct), CancellationToken.None);
        return jobs.Count;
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

    private async Task RunAsync(ClaimedJob job, CancellationToken stopping)
    {
        try
        {
            await RecordAsync(job, await OutcomeAsync(job, stopping).ConfigureAwait(false)).ConfigureAwait(false);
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

    private async Task<JobOutcome?> OutcomeAsync(ClaimedJob job, CancellationToken stopping)
    {
        if (!_handlers.TryGetValue(job.JobType, out var handler)) return new JobOutcome.DeadLetter(JobOutcome.JobNotOnThisHost);
        var due = _clock.GetUtcNow() + _options.Timeout;
        using var deadline = new CancellationTokenSource(_options.Timeout, _clock);
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(stopping, deadline.Token);
        var attempt = new JobAttempt(job.JobId, job.Payload, IsLast(job), due, () => RenewLeaseAsync(job, stopping), job.Lease.Owner);
        try
        {
            return await handler.RunAsync(attempt, linked.Token).ConfigureAwait(false);
        }
#pragma warning disable CA1031
        catch (Exception e)
#pragma warning restore CA1031
        {
            return stopping.IsCancellationRequested && IsCancellation(e) ? null : handler.Outcome(e) ?? Fault(e);
        }
    }

    private bool IsLast(ClaimedJob job) => job.AttemptCount >= _options.MaxAttempts;

    private static bool IsCancellation(Exception? e) => e switch
    {
        null => false,
        OperationCanceledException => true,
        AggregateException { InnerExceptions: { Count: > 0 } inner } => inner.All(IsCancellation),
        _ => IsCancellation(e.InnerException),
    };

    private static JobOutcome Fault(Exception e) => e switch
    {
        PlatformRequestRejectedException => new JobOutcome.DeadLetter(JobOutcome.ExceptionCode(e)),
        OperationCanceledException => new JobOutcome.Retry(JobOutcome.Timeout),
        PlatformUnavailableException => new JobOutcome.Retry(PlatformUnavailableException.Code),
        _ => new JobOutcome.Retry(JobOutcome.ExceptionCode(e)),
    };

    private async Task RenewLeaseAsync(ClaimedJob job, CancellationToken ct)
    {
        if (!await _queue.RenewLeaseAsync(job.Lease, _clock.GetUtcNow() + _options.Lease, ct).ConfigureAwait(false))
            throw new InvalidOperationException($"Job {job.JobId} lost its lease");
    }

    private Task RecordAsync(ClaimedJob job, JobOutcome? outcome) => outcome switch
    {
        null => ReleaseAsync(job),
        JobOutcome.Done d => CompleteAsync(job, d.Revision),
        JobOutcome.DoneWithItsRevision => Succeeded(),
        JobOutcome.DeadLetter d => FailAsync(job, d.Code, deadLetter: true),
        JobOutcome.Retry r => FailAsync(job, r.Code, IsLast(job)),
        JobOutcome.Defer d => DeferAsync(job, d),
        _ => throw new System.Diagnostics.UnreachableException($"Job outcome {outcome.GetType().Name} has no record"),
    };

    private async Task ReleaseAsync(ClaimedJob job)
    {
        var released = await _queue.ReleaseAsync(job.Lease, new JobLimits(_options.MaxReleases, _options.MaxAttempts), _clock.GetUtcNow(), CancellationToken.None).ConfigureAwait(false);
        WarnIfLeaseLost(job, released is not null, "RELEASED");
        if (released == JobStatus.DeadLetter) JobTelemetry.Failed(JobOutcome.ReleaseLimit, deadLetter: true);
        else JobTelemetry.Ended("RELEASED");
    }

    private async Task CompleteAsync(ClaimedJob job, int? revision)
    {
        WarnIfLeaseLost(job, await _queue.CompleteAsync(job.Lease, revision, _clock.GetUtcNow(), CancellationToken.None).ConfigureAwait(false), "SUCCEEDED");
        await Succeeded().ConfigureAwait(false);
    }

    private static Task Succeeded()
    {
        JobTelemetry.Ended("SUCCEEDED");
        return Task.CompletedTask;
    }

    private async Task DeferAsync(ClaimedJob job, JobOutcome.Defer deferred)
    {
        var due = _clock.GetUtcNow() + (deferred.Pause ?? _options.RetryDelay);
        WarnIfLeaseLost(job, await _queue.DeferAsync(job.Lease, deferred.Code, due, CancellationToken.None).ConfigureAwait(false), deferred.Code);
        JobTelemetry.Deferred(deferred.Code);
    }

    private async Task FailAsync(ClaimedJob job, string errorCode, bool deadLetter)
    {
        var now = _clock.GetUtcNow();
        var failure = new JobFailure(errorCode, deadLetter, now + (_options.RetryDelay * Math.Pow(2, job.AttemptCount - 1)));
        WarnIfLeaseLost(job, await _queue.FailAsync(job.Lease, failure, now, CancellationToken.None).ConfigureAwait(false), errorCode);
        JobTelemetry.Failed(errorCode, deadLetter);
    }

    private void WarnIfLeaseLost(ClaimedJob job, bool held, string outcome)
    {
        if (!held) Warn?.Invoke($"Job {job.JobId}: {outcome} not recorded, its lease had passed to another worker");
    }
}

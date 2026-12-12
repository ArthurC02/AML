using Aml.Core.SharedKernel;
using Aml.Services.Host;
using Aml.Services.Ports;

namespace Aml.Services.Jobs;

public sealed record BatchSubmitted(string BatchId, int Queued, IReadOnlyList<string> Duplicates);

public enum BatchView { NotYetSucceeded, Every }

public sealed record BatchStatus(string BatchId, int Pending, int Running, int Succeeded, int DeadLetter, IReadOnlyList<JobItem> Items, string? NextPageToken = null);

public sealed record BatchOptions
{
    public int MaxWorkers { get; init; } = 32; // without the ONNX models an analysis is about 0.6 ms of CPU and the jobs mostly wait on commits, which group commit shares; with them see pipeline-api-and-batch.md (bounded workers)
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
public sealed class BatchService(IJobStore queue, BatchOptions options, TimeProvider clock, params IEnumerable<IJobHandler> handlers)
{
    public const string InvalidPayload = "INVALID_PAYLOAD";
    public const string Timeout = "TIMEOUT";
    public const string LeaseExpired = "LEASE_EXPIRED"; // written by the job store when it reclaims an expired lease
    public const string ReleaseLimit = "RELEASE_LIMIT"; // written by the job store when a job interrupted past Batch:MaxReleases spends its attempts
    public const string JobNotOnThisHost = "JOB_NOT_ON_THIS_HOST"; // a job type this host does not run (a FETCH_PAGE left on the bank host after the switch to Platform:Url)

    public static string ExceptionCode(Exception e) => "EXCEPTION:" + e.GetType().Name;

    private readonly Dictionary<string, IJobHandler> _handlers = handlers.ToDictionary(h => h.JobType, StringComparer.Ordinal);

    // A new lease owner per claim: a job whose lease expired and that this process claims again is not the earlier attempt's.
    private static string NewLeaseOwner() => $"{Environment.MachineName}:{Guid.NewGuid():N}";

    private readonly SemaphoreSlim _slots = new(options.MaxWorkers, options.MaxWorkers);

    public BatchOptions Options => options;

    public Action<string>? Warn { get; set; }

    /// <param name="jobsOfBatch">The jobs to queue, given the new batch's id.</param>
    public async Task<BatchSubmitted> SubmitAsync(Func<string, IReadOnlyList<NewJob>> jobsOfBatch, CancellationToken ct)
    {
        var batchId = Guid.CreateVersion7().ToString();
        var jobs = jobsOfBatch(batchId);
        var queued = (await queue.EnqueueAsync(jobs, clock.GetUtcNow(), ct).ConfigureAwait(false)).ToHashSet(StringComparer.Ordinal);
        var duplicates = jobs.Where(j => !queued.Contains(j.JobId)).Select(j => j.IdempotencyKey).ToList();
        return new BatchSubmitted(batchId, jobs.Count - duplicates.Count, duplicates);
    }

    public async Task<BatchStatus?> GetAsync(string batchId, CancellationToken ct, BatchView view = BatchView.Every, JobStatus? status = null,
        int pageSize = int.MaxValue - 1, (DateTimeOffset At, string Id)? after = null)
    {
        var counts = await queue.CountsAsync(batchId, ct).ConfigureAwait(false);
        if (counts.Count == 0) return null;
        var rows = await queue.ListItemsAsync(batchId, ct, StatusesToList(view, status), after, pageSize + 1).ConfigureAwait(false);
        var (page, next) = PageToken.Page(rows, pageSize, j => (j.CreatedAt, j.JobId));
        int Count(JobStatus st) => counts.GetValueOrDefault(st);
        return new BatchStatus(batchId, Count(JobStatus.Pending), Count(JobStatus.Running), Count(JobStatus.Succeeded), Count(JobStatus.DeadLetter), page, next);
    }

    private static IReadOnlyCollection<JobStatus>? StatusesToList(BatchView view, JobStatus? status) =>
        status is { } only ? [only]
        : view == BatchView.NotYetSucceeded ? [JobStatus.Pending, JobStatus.Running, JobStatus.DeadLetter]
        : null;

    public Task<int> RerunAsync(string batchId, CancellationToken ct) => queue.RerunAsync(batchId, clock.GetUtcNow(), ct);

    public async Task<int> FillAsync(CancellationToken ct) => (await StartAsync(ct).ConfigureAwait(false)).Count;

    public async Task DrainAsync(CancellationToken ct)
    {
        for (var taken = 0; taken < options.MaxWorkers; taken++) await _slots.WaitAsync(ct).ConfigureAwait(false);
        _slots.Release(options.MaxWorkers);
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
        // Task.Run: CPU-bound work and synchronous SQLite would otherwise run jobs one by one; no token, or an unstarted job keeps its slot.
        return jobs.Select(j => Task.Run(() => RunInSlotAsync(j, ct), CancellationToken.None)).ToList();
    }

    private async Task<IReadOnlyList<ClaimedJob>> ReclaimAndClaimAsync(int free, CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        // A reclaimed job waits a retry delay: if it crashed its worker, the next one is not taken down at once with it.
        var (reclaimed, deadLettered) = await queue.ReclaimExpiredAsync(options.MaxAttempts, now, now + options.RetryDelay, ct).ConfigureAwait(false);
        ReportReclaimed(reclaimed, deadLettered);
        await UpkeepAsync(ct).ConfigureAwait(false);
        // No token: a claim cancelled after its commit would leave jobs RUNNING with no task to run or release them.
        return await queue.ClaimAsync(NewLeaseOwner(), free, now, now + options.Lease, CancellationToken.None).ConfigureAwait(false);
    }

    private void ReportReclaimed(int reclaimed, int deadLettered)
    {
        if (reclaimed + deadLettered > 0)
            Warn?.Invoke($"{reclaimed + deadLettered} job(s) whose worker stopped without a word were reclaimed ({LeaseExpired})");
        if (reclaimed > 0) JobTelemetry.JobAttempts.Add(reclaimed, new KeyValuePair<string, object?>("outcome", "RECLAIMED"));
        if (deadLettered > 0) JobTelemetry.JobAttempts.Add(deadLettered, new("outcome", "DEAD_LETTER"), new("error_code", LeaseExpired));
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
        : RecordAsync(job, new JobOutcome.DeadLetter(JobTypes.All.Contains(job.JobType) ? JobNotOnThisHost : InvalidPayload));

    private async Task RunGuardedAsync(ClaimedJob job, IJobHandler handler, CancellationToken ct)
    {
        var due = clock.GetUtcNow() + options.Timeout;
        // The constructor, unlike CancelAfter, cancels at once for a zero timeout.
        using var deadline = new CancellationTokenSource(options.Timeout, clock);
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(ct, deadline.Token);
        JobOutcome outcome;
        try
        {
            var attempt = new JobAttempt(job.JobId, job.Payload, job.AttemptCount >= options.MaxAttempts, due, () => RenewLeaseBeforeWriteAsync(job, ct));
            outcome = await handler.RunAsync(attempt, linked.Token).ConfigureAwait(false);
        }
#pragma warning disable CA1031 // a cancellation, or an error wrapping only cancellations, is taken as the stop (pipeline-api-and-batch.md#job-handlers)
        catch (Exception e) when (ct.IsCancellationRequested && IsCancellation(e))
#pragma warning restore CA1031
        {
            await ReleaseAsync(job).ConfigureAwait(false);
            return;
        }
#pragma warning disable CA1031 // failure isolation: one item's error must not stop the batch
        catch (Exception e)
#pragma warning restore CA1031
        {
            outcome = FailureOutcome(job, handler, ct.IsCancellationRequested ? FirstNotCancelled(e) : e);
        }
        // Outside the stop's catch: the completion write takes no token, so its failure is an attempt failed, never the stop.
        var unrecorded = outcome is JobOutcome.Done ? await CompletionFailureAsync(job, handler, outcome).ConfigureAwait(false) : outcome;
        if (unrecorded is not null) await RecordAsync(job, unrecorded).ConfigureAwait(false);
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

    private async Task ReleaseAsync(ClaimedJob job)
    {
        var released = await queue.ReleaseAsync(job.JobId, job.LeaseOwner, options.MaxReleases, options.MaxAttempts, clock.GetUtcNow(), CancellationToken.None).ConfigureAwait(false);
        if (released is null) Warn?.Invoke($"Job {job.JobId}: not released on shutdown, its lease had passed to another worker");
        if (released == JobStatus.DeadLetter) JobTelemetry.JobAttempts.Add(1, new("outcome", "DEAD_LETTER"), new("error_code", ReleaseLimit));
        else JobTelemetry.JobAttempts.Add(1, new KeyValuePair<string, object?>("outcome", "RELEASED"));
    }

    private async Task<JobOutcome?> CompletionFailureAsync(ClaimedJob job, IJobHandler handler, JobOutcome done)
    {
        try
        {
            await RecordAsync(job, done).ConfigureAwait(false);
            return null;
        }
#pragma warning disable CA1031 // failure isolation, as for the attempt itself
        catch (Exception e)
#pragma warning restore CA1031
        {
            return FailureOutcome(job, handler, e);
        }
    }

    // A handler's mapping that throws, or calls a failed attempt done, is its defect: the job's own exception is recorded.
    private JobOutcome FailureOutcome(ClaimedJob job, IJobHandler handler, Exception e)
    {
        JobOutcome? outcome;
        try
        {
            outcome = handler.Outcome(e);
        }
#pragma warning disable CA1031 // the mapping's own failure must not leave the job RUNNING until its lease expires
        catch (Exception second)
#pragma warning restore CA1031
        {
            Warn?.Invoke($"Job {job.JobId}: its handler's outcome for {e.GetType().Name} threw {second.GetType().Name}; recorded as a fault");
            return Fault(e);
        }
        if (outcome is JobOutcome.Done) Warn?.Invoke($"Job {job.JobId}: its handler called {e.GetType().Name} done; recorded as a fault");
        return outcome is null or JobOutcome.Done ? Fault(e) : outcome;
    }

    private static JobOutcome Fault(Exception e) => e switch
    {
        PlatformRequestRejectedException => new JobOutcome.DeadLetter(ExceptionCode(e)),
        OperationCanceledException => new JobOutcome.Retry(Timeout),
        PlatformUnavailableException => new JobOutcome.Retry(PlatformUnavailableException.Code),
        _ => new JobOutcome.Retry(ExceptionCode(e)),
    };

    // Every case of JobOutcome, whose constructor is private: no outcome passes unrecorded.
    private async Task RecordAsync(ClaimedJob job, JobOutcome outcome)
    {
        switch (outcome)
        {
            case JobOutcome.Done done:
                await CompleteAsync(job, done).ConfigureAwait(false);
                break;
            case JobOutcome.DeadLetter d:
                await FailAsync(job, d.Code, deadLetter: true).ConfigureAwait(false);
                break;
            case JobOutcome.Retry r:
                await FailAsync(job, r.Code, deadLetter: job.AttemptCount >= options.MaxAttempts).ConfigureAwait(false);
                break;
            case JobOutcome.Defer d:
                await DeferAsync(job, d).ConfigureAwait(false);
                break;
            default:
                throw new System.Diagnostics.UnreachableException($"Job outcome {outcome.GetType().Name} has no record");
        }
    }

    private async Task CompleteAsync(ClaimedJob job, JobOutcome.Done done)
    {
        // Outcome writes take no token: once the analysis is stored, a stopping host still records it.
        if (!await queue.CompleteAsync(job.JobId, job.LeaseOwner, done.CaseId, done.Revision, clock.GetUtcNow(), CancellationToken.None).ConfigureAwait(false))
            Warn?.Invoke($"Job {job.JobId}: completed, but its lease had passed to another worker; the job state was left to that worker");
        JobTelemetry.JobAttempts.Add(1, new KeyValuePair<string, object?>("outcome", "SUCCEEDED"));
    }

    // Never spends the attempt budget or dead-letters.
    private async Task DeferAsync(ClaimedJob job, JobOutcome.Defer d)
    {
        JobTelemetry.JobAttempts.Add(1, new("outcome", "DEFERRED"), new("error_code", d.Code));
        var after = d.Backoff ? ExponentialBackoff(job.AttemptCount) : options.RetryDelay;
        if (!await queue.DeferAsync(job.JobId, job.LeaseOwner, d.Code, clock.GetUtcNow() + after, CancellationToken.None).ConfigureAwait(false))
            Warn?.Invoke($"Job {job.JobId}: deferral not recorded, its lease had passed to another worker");
    }

    private async Task RenewLeaseBeforeWriteAsync(ClaimedJob job, CancellationToken ct)
    {
        if (!await queue.RenewLeaseAsync(job.JobId, job.LeaseOwner, clock.GetUtcNow() + options.Lease, ct).ConfigureAwait(false))
            throw new InvalidOperationException($"Job {job.JobId} lost its lease");
    }

    private TimeSpan ExponentialBackoff(int attemptCount) => options.RetryDelay * Math.Pow(2, Math.Max(0, attemptCount - 1));

    private async Task FailAsync(ClaimedJob job, string errorCode, bool deadLetter)
    {
        JobTelemetry.JobAttempts.Add(1, new("outcome", deadLetter ? "DEAD_LETTER" : "RETRY"), new("error_code", errorCode));
        var now = clock.GetUtcNow();
        var next = now + ExponentialBackoff(job.AttemptCount);
        if (!await queue.FailAsync(job.JobId, job.LeaseOwner, deadLetter, errorCode, next, now, CancellationToken.None).ConfigureAwait(false))
            Warn?.Invoke($"Job {job.JobId}: failure {errorCode} not recorded, its lease had passed to another worker");
    }
}

using System.Text.Json;
using Aml.Contracts;
using Aml.Core.Cases;
using Aml.Core.CaseState;
using Aml.Services.Ports;
using Aml.Core.Screening;
using Aml.Core.Shared;

namespace Aml.Services;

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

[System.Diagnostics.CodeAnalysis.SuppressMessage("Design", "CA1001", Justification = "The slot semaphore holds no handle and must outlive a drain that overruns the host's shutdown timeout.")]
public sealed class BatchService(IJobStore queue, CaseAnalysisJob? analyses, BatchOptions options, TimeProvider clock,
    PageFetcher? pages = null, SearchService? searches = null, CasePagesService? casePages = null)
{
    public const string InvalidInput = "INVALID_INPUT";
    public const string InvalidPayload = "INVALID_PAYLOAD";
    public const string Timeout = "TIMEOUT";
    public const string StageNoAnswer = "STAGE_NO_ANSWER"; // a configured stage model's answer is missing; retried, the last attempt writes
    public const string InputSuperseded = "INPUT_SUPERSEDED"; // a page-waiting job's re-analysis overtaken by a newer revision; run again, the attempt not counted
    public const string SearchPagesPending = "SEARCH_PAGES_PENDING"; // a search's kept pages still being fetched; looked at again, the attempt not counted
    public const string CasePagesPending = "CASE_PAGES_PENDING"; // a Case's URLs' pages still being fetched; looked at again, the attempt not counted
    public const string LeaseExpired = "LEASE_EXPIRED"; // written by the job store when it reclaims an expired lease
    public const string ReleaseLimit = "RELEASE_LIMIT"; // written by the job store when a job interrupted past Batch:MaxReleases spends its attempts
    public const string PlatformUnavailable = "PLATFORM_UNAVAILABLE"; // the public-data platform did not answer; retried as any failed attempt
    public const string SearchProviderFault = "SEARCH_PROVIDER_FAULT"; // the search provider refused this host (key, model, project); dead-lettered at once
    public const string JobNotOnThisHost = "JOB_NOT_ON_THIS_HOST"; // a job type this host does not run (a FETCH_PAGE left on the bank host after the switch to Platform:Url)

    public static string ExceptionCode(Exception e) => "EXCEPTION:" + e.GetType().Name;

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

    public async Task<int> RunOnceAsync(CancellationToken ct)
    {
        var running = await StartAsync(ct).ConfigureAwait(false);
        await Task.WhenAll(running).ConfigureAwait(false);
        return running.Count;
    }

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
            var now = clock.GetUtcNow();
            // A reclaimed job waits a retry delay: if it crashed its worker, the next one is not taken down at once with it.
            var (reclaimed, deadLettered) = await queue.ReclaimExpiredAsync(options.MaxAttempts, now, now + options.RetryDelay, ct).ConfigureAwait(false);
            if (reclaimed + deadLettered > 0)
                Warn?.Invoke($"{reclaimed + deadLettered} job(s) whose worker stopped without a word were reclaimed ({LeaseExpired})");
            if (reclaimed > 0) JobTelemetry.JobAttempts.Add(reclaimed, new KeyValuePair<string, object?>("outcome", "RECLAIMED"));
            if (deadLettered > 0) JobTelemetry.JobAttempts.Add(deadLettered, new("outcome", "DEAD_LETTER"), new("error_code", LeaseExpired));
            if (pages is not null && await pages.QueueStrandedAsync(ct).ConfigureAwait(false) is > 0 and var stranded)
                Warn?.Invoke($"{stranded} page(s) left PENDING without their fetch job were repaired (the job queued, or the page put under the job holding its key)");
            // No token: a claim cancelled after its commit would leave jobs RUNNING with no task to run or release them.
            jobs = await queue.ClaimAsync(NewLeaseOwner(), free, now, now + options.Lease, CancellationToken.None).ConfigureAwait(false);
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

    private Task RunAsync(ClaimedJob job, CancellationToken ct) => job.JobType switch
    {
        CaseAnalysisJob.AnalyzeCase when analyses is not null => RunAnalysisAsync(job, analyses, ct),
        PageFetcher.FetchPage when pages is not null => RunPageAsync(job, pages, ct),
        SearchService.SearchWeb when searches is { Configured: true } => RunSearchAsync(job, searches, ct),
        CasePagesService.PinCasePages when casePages is not null => RunCasePagesAsync(job, casePages, ct),
        CaseAnalysisJob.AnalyzeCase or PageFetcher.FetchPage or SearchService.SearchWeb or CasePagesService.PinCasePages => DeadLetterAsync(job, JobNotOnThisHost),
        _ => DeadLetterAsync(job, InvalidPayload),
    };

    private async Task RunAnalysisAsync(ClaimedJob job, CaseAnalysisJob analyses, CancellationToken ct)
    {
        CaseJobReading reading;
        try
        {
            reading = analyses.Read(job.Payload);
        }
#pragma warning disable CA1031 // failure isolation, as in RunGuardedAsync
        catch (Exception e)
#pragma warning restore CA1031
        {
            await FailedAsync(job, e).ConfigureAwait(false);
            return;
        }
        if (reading.Refusal is { } refusal)
        {
            await DeadLetterAsync(job, refusal).ConfigureAwait(false);
            return;
        }
        await RunGuardedAsync(job, async deadline =>
            await analyses.RunAsync(reading, () => RenewLeaseBeforeWriteAsync(job, ct), job.JobId, job.AttemptCount >= options.MaxAttempts, deadline)
                .ConfigureAwait(false), ct).ConfigureAwait(false);
    }

    private Task RunPageAsync(ClaimedJob job, PageFetcher pages, CancellationToken ct)
    {
        if (ReadPagePayload(job) is not { } page) return DeadLetterAsync(job, InvalidPayload);

        var due = clock.GetUtcNow() + options.Timeout;
        return RunGuardedAsync(job, async deadline =>
        {
            await pages.FetchAsync(page, job.JobId, job.AttemptCount >= options.MaxAttempts, () => RenewLeaseBeforeWriteAsync(job, ct), deadline, due).ConfigureAwait(false);
            return (null, null);
        }, ct);
    }

    private Task RunSearchAsync(ClaimedJob job, SearchService searches, CancellationToken ct) =>
        ReadCasePayload<SearchJob>(job) is { SearchId: not null } search
            ? RunGuardedAsync(job, async deadline =>
            {
                var (caseId, revision) = await searches.RunAsync(search, () => RenewLeaseBeforeWriteAsync(job, ct), job.AttemptCount >= options.MaxAttempts, deadline).ConfigureAwait(false);
                return (caseId, revision);
            }, ct)
            : DeadLetterAsync(job, InvalidPayload);

    private Task RunCasePagesAsync(ClaimedJob job, CasePagesService casePages, CancellationToken ct) =>
        ReadCasePayload<CasePagesJob>(job) is { CaseId: not null, PageIds: not null } pinning
            ? RunGuardedAsync(job, async deadline =>
                await casePages.RunAsync(pinning, () => RenewLeaseBeforeWriteAsync(job, ct), job.AttemptCount >= options.MaxAttempts, deadline).ConfigureAwait(false), ct)
            : DeadLetterAsync(job, InvalidPayload);

    private async Task RunGuardedAsync(ClaimedJob job, Func<CancellationToken, Task<(string? CaseId, int? Revision)>> work, CancellationToken ct)
    {
        // The constructor, unlike CancelAfter, cancels at once for a zero timeout.
        using var deadline = new CancellationTokenSource(options.Timeout, clock);
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(ct, deadline.Token);
        try
        {
            var (caseId, revision) = await work(linked.Token).ConfigureAwait(false);
            // Outcome writes take no token: once the analysis is stored, a stopping host still records it.
            if (!await queue.CompleteAsync(job.JobId, job.LeaseOwner, caseId, revision, clock.GetUtcNow(), CancellationToken.None).ConfigureAwait(false))
                Warn?.Invoke($"Job {job.JobId}: completed, but its lease had passed to another worker; the job state was left to that worker");
            JobTelemetry.JobAttempts.Add(1, new KeyValuePair<string, object?>("outcome", "SUCCEEDED"));
        }
#pragma warning disable CA1031 // whatever the stop surfaced as (a cancellation, or a database error wrapping one), the job is not at fault
        catch (Exception) when (ct.IsCancellationRequested)
#pragma warning restore CA1031
        {
            var released = await queue.ReleaseAsync(job.JobId, job.LeaseOwner, options.MaxReleases, options.MaxAttempts, clock.GetUtcNow(), CancellationToken.None).ConfigureAwait(false);
            if (released is null) Warn?.Invoke($"Job {job.JobId}: not released on shutdown, its lease had passed to another worker");
            if (released == JobStatus.DeadLetter) JobTelemetry.JobAttempts.Add(1, new("outcome", "DEAD_LETTER"), new("error_code", ReleaseLimit));
            else JobTelemetry.JobAttempts.Add(1, new KeyValuePair<string, object?>("outcome", "RELEASED"));
        }
        catch (StageAnswerMissingException)
        {
            await FailAsync(job, StageNoAnswer, deadLetter: false).ConfigureAwait(false);
        }
        catch (CaseInputSupersededException)
        {
            // A lost race never spends the attempt budget or dead-letters.
            JobTelemetry.JobAttempts.Add(1, new("outcome", "DEFERRED"), new("error_code", InputSuperseded));
            if (!await queue.DeferAsync(job.JobId, job.LeaseOwner, InputSuperseded, clock.GetUtcNow() + ExponentialBackoff(job.AttemptCount), CancellationToken.None).ConfigureAwait(false))
                Warn?.Invoke($"Job {job.JobId}: deferral not recorded, its lease had passed to another worker");
        }
        catch (PagesPendingException e)
        {
            // Waiting for pages never spends the attempt budget or dead-letters.
            JobTelemetry.JobAttempts.Add(1, new("outcome", "DEFERRED"), new("error_code", e.Message));
            if (!await queue.DeferAsync(job.JobId, job.LeaseOwner, e.Message, clock.GetUtcNow() + options.RetryDelay, CancellationToken.None).ConfigureAwait(false))
                Warn?.Invoke($"Job {job.JobId}: deferral not recorded, its lease had passed to another worker");
        }
        catch (PageFetchRetryException e)
        {
            await FailAsync(job, e.Message, deadLetter: false).ConfigureAwait(false);
        }
        catch (Exception e) when (e is PlatformRequestRejectedException or Core.Pages.WebSearchRejectedException)
        {
            await DeadLetterAsync(job, ExceptionCode(e)).ConfigureAwait(false);
        }
        catch (Core.Pages.WebSearchProviderFaultException)
        {
            // Refused this host, not the query: every attempt meets it until an operator fixes the settings.
            await DeadLetterAsync(job, SearchProviderFault).ConfigureAwait(false);
        }
#pragma warning disable CA1031 // failure isolation: one item's error must not stop the batch
        catch (Exception e)
#pragma warning restore CA1031
        {
            await FailedAsync(job, e).ConfigureAwait(false);
        }
    }

    private Task FailedAsync(ClaimedJob job, Exception e)
    {
        var code = e switch
        {
            OperationCanceledException => Timeout,
            PlatformUnavailableException => PlatformUnavailable,
            _ => ExceptionCode(e),
        };
        return FailAsync(job, code, deadLetter: job.AttemptCount >= options.MaxAttempts);
    }

    private static T? ReadCasePayload<T>(ClaimedJob job) where T : class
    {
        try
        {
            return JsonSerializer.Deserialize<T>(job.Payload, CaseJson.Options);
        }
        catch (Exception e) when (e is JsonException or ArgumentNullException or NotSupportedException)
        {
            return null;
        }
    }

    private static PageJob? ReadPagePayload(ClaimedJob job)
    {
        try
        {
            return JsonSerializer.Deserialize<PageJob>(job.Payload, CaseJson.Options) is { PageId: not null, Url: not null } page ? page : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private async Task RenewLeaseBeforeWriteAsync(ClaimedJob job, CancellationToken ct)
    {
        if (!await queue.RenewLeaseAsync(job.JobId, job.LeaseOwner, clock.GetUtcNow() + options.Lease, ct).ConfigureAwait(false))
            throw new InvalidOperationException($"Job {job.JobId} lost its lease");
    }

    private Task DeadLetterAsync(ClaimedJob job, string errorCode) => FailAsync(job, errorCode, deadLetter: true);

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

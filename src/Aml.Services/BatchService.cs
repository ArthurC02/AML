using System.Text.Json;
using Aml.Core.Cases;
using Aml.Core.CaseState;
using Aml.Services.Ports;
using Aml.Core.Screening;

namespace Aml.Services;

/// <param name="PageIds">Received pages (POST /api/pages) to screen the subject against as well; each must be READ.</param>
/// <param name="SearchList">Also search the list database for the subject's candidates (by document, exact name and reading), pinned at submission.</param>
/// <param name="PageUrls">URLs of pages to screen the subject against as well (taken as <see cref="Core.Pages.PageUrls"/> takes them):
/// submitted with the request, the pages READ then pinned, the others by the Case's PIN_CASE_PAGES job (<see cref="CasePagesService"/>).
/// A batch item's are taken at submission into its files, and its job holds none.</param>
public sealed record BatchItemRequest(string SubjectRef, string TriggerEventId, IReadOnlyDictionary<string, string> Files, IReadOnlyList<string>? PageIds = null,
    bool SearchList = false, IReadOnlyList<string?>? PageUrls = null);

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

    /// <summary>
    /// How long a stopping host waits for running jobs to record their outcome or go back to the queue. Above Timeout, so an
    /// analysis already under way can finish; a container's grace period (Kubernetes terminationGracePeriodSeconds) must
    /// be longer still, or the process is killed first and the jobs wait out their lease.
    /// </summary>
    public TimeSpan ShutdownTimeout { get; init; } = TimeSpan.FromMinutes(2.5);

    /// <summary>Refuses settings that cannot work, at startup rather than on the first job.</summary>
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

/// <summary>At most MaxWorkers jobs in flight; a finished job frees its slot for the next one at once. Each host runs the
/// job types it has the services for: the platform has no Case service (<paramref name="cases"/> and <paramref name="read"/>
/// null), the bank host with Platform:Url no page service; a job of another type is dead-lettered as JOB_NOT_ON_THIS_HOST.</summary>
[System.Diagnostics.CodeAnalysis.SuppressMessage("Design", "CA1001", Justification = "The slot semaphore holds no handle and must outlive a drain that overruns the host's shutdown timeout.")]
public sealed class BatchService(IJobStore queue, CaseService? cases, CaseFilesReader? read, BatchOptions options, TimeProvider clock,
    PageService? pages = null, SearchService? searches = null, CasePagesService? casePages = null)
{
    public const string AnalyzeCase = "ANALYZE_CASE";
    public const string InvalidInput = "INVALID_INPUT";
    public const string InvalidPayload = "INVALID_PAYLOAD";
    public const string Timeout = "TIMEOUT";
    public const string StageNoAnswer = "STAGE_NO_ANSWER"; // a configured stage model's answer is missing; retried, the last attempt writes
    public const string InputSuperseded = "INPUT_SUPERSEDED"; // a search's re-analysis overtaken by a newer revision; run again, the attempt not counted
    public const string SearchPagesPending = "SEARCH_PAGES_PENDING"; // a search's kept pages still being fetched; looked at again, the attempt not counted
    public const string CasePagesPending = "CASE_PAGES_PENDING"; // a Case's URLs' pages still being fetched; looked at again, the attempt not counted
    public const string LeaseExpired = "LEASE_EXPIRED"; // written by the job store when it reclaims an expired lease
    public const string ReleaseLimit = "RELEASE_LIMIT"; // written by the job store when a job interrupted past Batch:MaxReleases spends its attempts
    public const string PlatformUnavailable = "PLATFORM_UNAVAILABLE"; // the public-data platform did not answer; retried as any failed attempt
    public const string SearchProviderFault = "SEARCH_PROVIDER_FAULT"; // the search provider refused this host (key, model, project); dead-lettered at once
    public const string JobNotOnThisHost = "JOB_NOT_ON_THIS_HOST"; // a job type this host does not run (a FETCH_PAGE left on the bank host after the switch to Platform:Url)

    public static string ExceptionCode(Exception e) => "EXCEPTION:" + e.GetType().Name;

    /// <summary>
    /// One key per alert: the trigger's length goes first, so a ':' inside a ref cannot make two alerts read as one
    /// (trigger "a:b" with subject "c" and trigger "a" with subject "b:c").
    /// </summary>
    public static string IdempotencyKey(BatchItemRequest item) => $"{AnalyzeCase}:{item.TriggerEventId.Length}:{item.TriggerEventId}:{item.SubjectRef}";

    // A new lease owner per claim: a job whose lease expired and that this process claims again is not the earlier attempt's.
    private static string NewLeaseOwner() => $"{Environment.MachineName}:{Guid.NewGuid():N}";

    // Not disposed: it holds no handle (AvailableWaitHandle is never read), and disposing it while a drain outlives the
    // host's shutdown timeout would make every job still running throw on Release instead of recording its outcome.
    private readonly SemaphoreSlim _slots = new(options.MaxWorkers, options.MaxWorkers);

    public BatchOptions Options => options;

    public Action<string>? Warn { get; set; }

    public async Task<BatchSubmitted> SubmitAsync(IReadOnlyList<BatchItemRequest> items, CancellationToken ct)
    {
        var batchId = Guid.CreateVersion7().ToString();
        var jobs = items.Select(item => new NewJob(Guid.CreateVersion7().ToString(), AnalyzeCase, batchId,
            IdempotencyKey(item), JsonSerializer.Serialize(item, CaseJson.Options))).ToList();
        var queued = (await queue.EnqueueAsync(jobs, clock.GetUtcNow(), ct).ConfigureAwait(false)).ToHashSet(StringComparer.Ordinal);
        var duplicates = jobs.Where(j => !queued.Contains(j.JobId)).Select(j => j.IdempotencyKey).ToList();
        return new BatchSubmitted(batchId, items.Count - duplicates.Count, duplicates);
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

    /// <summary>Waits until every job started has recorded its outcome, or been released when the host stops.</summary>
    public async Task DrainAsync(CancellationToken ct)
    {
        for (var taken = 0; taken < options.MaxWorkers; taken++) await _slots.WaitAsync(ct).ConfigureAwait(false);
        _slots.Release(options.MaxWorkers);
    }

    // Every write of a job (claim, lease, Case, outcome) is replayable (docs/decisions.md#application-persistence-and-batch): if a power loss takes the newest of them,
    // the job is still queued or its lease expires, and it runs again; a batch item's Case takes the job's id, so the re-run
    // stores the same Case. The task started for each job inherits the scope.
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
            if (reclaimed > 0) AmlTelemetry.JobAttempts.Add(reclaimed, new KeyValuePair<string, object?>("outcome", "RECLAIMED"));
            if (deadLettered > 0) AmlTelemetry.JobAttempts.Add(deadLettered, new("outcome", "DEAD_LETTER"), new("error_code", LeaseExpired));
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
        AnalyzeCase when cases is not null && read is not null => RunAnalysisAsync(job, cases, read, ct),
        PageService.FetchPage when pages is not null => RunPageAsync(job, pages, ct),
        SearchService.SearchWeb when searches is { Configured: true } => RunSearchAsync(job, searches, ct),
        CasePagesService.PinCasePages when casePages is not null => RunCasePagesAsync(job, casePages, ct),
        AnalyzeCase or PageService.FetchPage or SearchService.SearchWeb or CasePagesService.PinCasePages => DeadLetterAsync(job, JobNotOnThisHost),
        _ => DeadLetterAsync(job, InvalidPayload),
    };

    private async Task RunAnalysisAsync(ClaimedJob job, CaseService cases, CaseFilesReader read, CancellationToken ct)
    {
        if (ReadCasePayload<BatchItemRequest>(job) is not { SubjectRef: not null, TriggerEventId: not null, Files: not null } item)
        {
            await DeadLetterAsync(job, InvalidPayload).ConfigureAwait(false);
            return;
        }

        if (await ReadInputOrDeadLetterAsync(job, item, read).ConfigureAwait(false) is not { } input) return;
        // Case creation is idempotent on (trigger, subject), so a retry after a crash reuses the stored revision. A revision
        // with a missing stage answer is held back until the last attempt.
        await RunGuardedAsync(job, async deadline =>
        {
            var record = await cases.CreateAsync(item.SubjectRef, item.TriggerEventId, input, deadline, item.Files,
                () => RenewLeaseBeforeWriteAsync(job, ct), job.JobId, job.AttemptCount >= options.MaxAttempts).ConfigureAwait(false);
            // The item's pages still being read, taken into its files at submission: the Case's PIN_CASE_PAGES job, queued
            // once (a re-run of this job after a lost write queues none).
            if (casePages is not null) await casePages.QueueAsync(record.CaseId, item.Files, deadline).ConfigureAwait(false);
            return (record.CaseId, record.CurrentRevision);
        }, ct).ConfigureAwait(false);
    }

    private Task RunPageAsync(ClaimedJob job, PageService pages, CancellationToken ct)
    {
        if (ReadPagePayload(job) is not { } page) return DeadLetterAsync(job, InvalidPayload);

        // The time the deadline token below falls, for the page judgment's calls to stop before it. A dead letter of this job,
        // here or by the job store, stores its page FAILED with the job's error code in the dead letter's transaction (IJobStore).
        var due = clock.GetUtcNow() + options.Timeout;
        return RunGuardedAsync(job, async deadline =>
        {
            await pages.FetchAsync(page, job.JobId, job.AttemptCount >= options.MaxAttempts, () => RenewLeaseBeforeWriteAsync(job, ct), deadline, due).ConfigureAwait(false);
            return (null, null);
        }, ct);
    }

    // A dead letter of this job, here or by the job store, stores its search run FAILED with the job's error code in the dead
    // letter's transaction (IJobStore), as a FETCH_PAGE job's page.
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
        // CaseService checks the deadline before writing. The constructor, unlike CancelAfter, cancels at once for a zero timeout.
        // The deadline runs on the injected clock, as every other time of a job does.
        using var deadline = new CancellationTokenSource(options.Timeout, clock);
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(ct, deadline.Token);
        try
        {
            var (caseId, revision) = await work(linked.Token).ConfigureAwait(false);
            // Outcome writes take no token: once the analysis is stored, a stopping host still records it.
            if (!await queue.CompleteAsync(job.JobId, job.LeaseOwner, caseId, revision, clock.GetUtcNow(), CancellationToken.None).ConfigureAwait(false))
                Warn?.Invoke($"Job {job.JobId}: completed, but its lease had passed to another worker; the job state was left to that worker");
            AmlTelemetry.JobAttempts.Add(1, new KeyValuePair<string, object?>("outcome", "SUCCEEDED"));
        }
#pragma warning disable CA1031 // whatever the stop surfaced as (a cancellation, or a database error wrapping one), the job is not at fault
        catch (Exception) when (ct.IsCancellationRequested)
#pragma warning restore CA1031
        {
            // Host stopping: the job goes back to the queue at once, and the interrupted attempt does not count. A Case already
            // stored is reused when it runs again (it takes the job's id).
            var released = await queue.ReleaseAsync(job.JobId, job.LeaseOwner, options.MaxReleases, options.MaxAttempts, clock.GetUtcNow(), CancellationToken.None).ConfigureAwait(false);
            if (released is null) Warn?.Invoke($"Job {job.JobId}: not released on shutdown, its lease had passed to another worker");
            if (released == JobStatus.DeadLetter) AmlTelemetry.JobAttempts.Add(1, new("outcome", "DEAD_LETTER"), new("error_code", ReleaseLimit));
            else AmlTelemetry.JobAttempts.Add(1, new KeyValuePair<string, object?>("outcome", "RELEASED"));
        }
        catch (StageAnswerMissingException)
        {
            // Not written (only attempts before the last hold it back): retried after the backoff, never DEAD_LETTER from here.
            await FailAsync(job, StageNoAnswer, deadLetter: false).ConfigureAwait(false);
        }
        catch (CaseInputSupersededException)
        {
            // Not written, and nothing failed: another analysis wrote a newer revision first. The job runs again after the
            // backoff on the latest input, with the attempt given back, so a lost race never spends the budget or dead-letters.
            AmlTelemetry.JobAttempts.Add(1, new("outcome", "DEFERRED"), new("error_code", InputSuperseded));
            if (!await queue.DeferAsync(job.JobId, job.LeaseOwner, InputSuperseded, clock.GetUtcNow() + ExponentialBackoff(job.AttemptCount), CancellationToken.None).ConfigureAwait(false))
                Warn?.Invoke($"Job {job.JobId}: deferral not recorded, its lease had passed to another worker");
        }
        catch (PagesPendingException e)
        {
            // A search's or a Case's pages are still being fetched by their own jobs: looked at again after the retry delay,
            // the attempt given back, so waiting never spends the budget or dead-letters.
            AmlTelemetry.JobAttempts.Add(1, new("outcome", "DEFERRED"), new("error_code", e.Message));
            if (!await queue.DeferAsync(job.JobId, job.LeaseOwner, e.Message, clock.GetUtcNow() + options.RetryDelay, CancellationToken.None).ConfigureAwait(false))
                Warn?.Invoke($"Job {job.JobId}: deferral not recorded, its lease had passed to another worker");
        }
        catch (PageFetchRetryException e)
        {
            // A transient page problem before the last attempt: retried after the backoff; the last attempt stores FAILED.
            await FailAsync(job, e.Message, deadLetter: false).ConfigureAwait(false);
        }
        catch (Exception e) when (e is PlatformRequestRejectedException or Core.Pages.WebSearchRejectedException)
        {
            // The platform or the search provider refused the request itself, which the same request meets again. Not retried.
            await DeadLetterAsync(job, ExceptionCode(e)).ConfigureAwait(false);
        }
        catch (Core.Pages.WebSearchProviderFaultException)
        {
            // The search provider refused this host, not the query: every attempt meets it until an operator fixes its settings.
            await DeadLetterAsync(job, SearchProviderFault).ConfigureAwait(false);
        }
#pragma warning disable CA1031 // failure isolation: one item's error must not stop the batch
        catch (Exception e)
#pragma warning restore CA1031
        {
            await FailedAsync(job, e).ConfigureAwait(false);
        }
    }

    // An attempt that threw: TIMEOUT, PLATFORM_UNAVAILABLE or EXCEPTION:<type>, retried while attempts are left, else dead-lettered.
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

    // Unusable files (the reader returns null) dead-letter at once as INVALID_INPUT: retrying the same files cannot help.
    // Anything the reader throws is a fault of the reader, not of the files: the attempt fails as any other does.
    private async Task<CaseInput?> ReadInputOrDeadLetterAsync(ClaimedJob job, BatchItemRequest item, CaseFilesReader read)
    {
        CaseInput? input;
        try
        {
            input = read(item.Files);
        }
#pragma warning disable CA1031 // failure isolation, as in RunGuardedAsync
        catch (Exception e)
#pragma warning restore CA1031
        {
            await FailedAsync(job, e).ConfigureAwait(false);
            return null;
        }
        if (input is null) await DeadLetterAsync(job, InvalidInput).ConfigureAwait(false);
        return input;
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
        AmlTelemetry.JobAttempts.Add(1, new("outcome", deadLetter ? "DEAD_LETTER" : "RETRY"), new("error_code", errorCode));
        var now = clock.GetUtcNow();
        var next = now + ExponentialBackoff(job.AttemptCount);
        if (!await queue.FailAsync(job.JobId, job.LeaseOwner, deadLetter, errorCode, next, now, CancellationToken.None).ConfigureAwait(false))
            Warn?.Invoke($"Job {job.JobId}: failure {errorCode} not recorded, its lease had passed to another worker");
    }
}

using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Aml.Contracts.Json;
using Aml.Core.PublicTextReading.Pages;
using Aml.Services.Jobs;
using Aml.Services.Ports;

namespace Aml.Services.PublicTextReading;

/// <summary>The FETCH_PAGE job's payload: never customer data.</summary>
public sealed record PageJob(string PageId, string Url);

public sealed class PageFetcher(IPageStore store, Func<Uri, CancellationToken, Task<PageFetch>> fetch, PageReader reader, TimeProvider clock) : IJobHandler
{
    public string JobType => JobTypes.FetchPage;

    /// <summary>Far above the gap between a submit's page write and its job write; a job queued inside it changes nothing, the
    /// submit's own insert of the same id then reading as already there.</summary>
    public static readonly TimeSpan StrandedAfter = TimeSpan.FromMinutes(1);

    // The ids follow from the key, so a submit repeated after a stop names the job the page is already queued under.
    internal static NewJob Job(PageReceipt page)
    {
        var key = $"{JobTypes.FetchPage}:{page.PageId}:{page.RequestedAt.UtcDateTime.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)}";
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(key));
        return new NewJob(new Guid(hash.AsSpan(0, 16)).ToString(), JobTypes.FetchPage, new Guid(hash.AsSpan(16, 16)).ToString(), key,
            JsonSerializer.Serialize(new PageJob(page.PageId, page.Url), CaseJson.Options));
    }

    public Task<int> QueueStrandedAsync(CancellationToken ct) => store.QueueStrandedAsync(clock.GetUtcNow() - StrandedAfter, Job, ct);

    public async Task<string?> UpkeepAsync(CancellationToken ct) => await QueueStrandedAsync(ct).ConfigureAwait(false) is > 0 and var stranded
        ? $"{stranded} page(s) left PENDING without their fetch job were repaired (the job queued, or the page put under the job holding its key)"
        : null;

    public async Task<JobOutcome> RunAsync(JobAttempt attempt, CancellationToken ct)
    {
        if (JobPayload.Read<PageJob>(attempt.Payload) is not { PageId: not null, Url: not null } page) return new JobOutcome.DeadLetter(BatchService.InvalidPayload);
        await FetchAsync(page, attempt.JobId, attempt.LastAttempt, attempt.BeforeWrite, ct, attempt.Due).ConfigureAwait(false);
        return new JobOutcome.Done();
    }

    public JobOutcome? Outcome(Exception e) => e switch
    {
        StageAnswerMissingException => new JobOutcome.Retry(StageAnswerMissingException.Code),
        PageFetchRetryException retry => new JobOutcome.Retry(retry.Message),
        _ => null,
    };

    public async Task FetchAsync(PageJob job, string jobId, bool lastAttempt, Func<Task> beforeWrite, CancellationToken ct, DateTimeOffset? deadline = null)
    {
        var stored = await store.GetAsync(job.PageId, ct).ConfigureAwait(false) ?? throw new InvalidOperationException($"Page {job.PageId} is not stored");
        if (StoredByJob(stored, jobId)) return;
        var fetched = await fetch(new Uri(job.Url), ct).ConfigureAwait(false);
        if (fetched.Transient && !lastAttempt) throw new PageFetchRetryException(fetched.Problem!);
        var fetchedAt = clock.GetUtcNow();
        var published = PageReadings.Published(fetched, fetchedAt);
        var reading = await reader.ReadAsync(job.PageId, fetched, fetchedAt, published, lastAttempt, deadline, ct).ConfigureAwait(false);
        // The read before the fetch is not stale here: the save writes only the columns set below, by page and job id.
        var outcome = stored.Page with
        {
            Status = reading is not null ? PageStatus.Read : fetched.Transient ? PageStatus.Failed : PageStatus.Refused,
            Problem = fetched.Problem,
            FinalUrl = fetched.FinalUrl,
            MediaType = fetched.MediaType,
            Title = fetched.Title,
            FetchedAt = fetchedAt,
            ContentHash = fetched.ContentHash,
            PublishedOn = reading is null ? null : published.On,
            PublishedOnSource = reading is null ? null : published.Source,
            Text = fetched.Text,
            Persons = reading?.Persons,
            OtherEvents = reading?.OtherEvents,
            Model = reading?.Model,
            Judgment = reading?.Judgment,
        };
        ct.ThrowIfCancellationRequested();
        await beforeWrite().ConfigureAwait(false);
        // False when the page was queued again under another job since; that job stores its own outcome.
        await store.SaveAsync(stored with { Page = outcome, JobId = jobId }, ct).ConfigureAwait(false);
    }

    // A retry's replay (pipeline-api-and-batch.md#controls): FAILED comes only from a last attempt or a dead job, so a rerun refetches it.
    private static bool StoredByJob(PageUnderJob stored, string jobId) =>
        stored.JobId == jobId && stored.Page.Status is PageStatus.Read or PageStatus.Refused;
}

public sealed class PageFetchRetryException : Exception
{
    public PageFetchRetryException() : base(PageProblems.Unreachable) { }

    public PageFetchRetryException(string problem) : base(problem) { }

    public PageFetchRetryException(string message, Exception inner) : base(message, inner) { }
}

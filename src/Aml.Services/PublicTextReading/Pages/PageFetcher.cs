using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Aml.Contracts.Json;
using Aml.Core.PublicTextReading.Pages;
using Aml.Core.SharedKernel.Ids;
using Aml.Services.Jobs;
using Aml.Services.Ports;
using Aml.Services.PublicTextReading.Stages;

namespace Aml.Services.PublicTextReading.Pages;

public sealed record PageJob(PageId PageId, string Url);

public sealed class PageFetcher(IPageStore store, IPublicPages pages, PageReader reader, TimeProvider clock, IPublicJudgments? judgments = null) : IJobHandler
{
    public string JobType => JobTypes.FetchPage;

    public static readonly TimeSpan StrandedAfter = TimeSpan.FromMinutes(1);

    internal static NewJob Job(PageReceipt page)
    {
        var key = $"{JobTypes.FetchPage}:{page.PageId}:{page.RequestedAt.UtcDateTime.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)}";
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(key));
        return new NewJob(new JobId(new Guid(hash.AsSpan(0, 16)).ToString()), JobTypes.FetchPage, new BatchId(new Guid(hash.AsSpan(16, 16)).ToString()), new IdempotencyKey(key),
            JsonSerializer.Serialize(new PageJob(page.PageId, page.Url), AmlJson.Options));
    }

    public Task<int> QueueStrandedAsync(CancellationToken ct) => store.QueueStrandedAsync(clock.GetUtcNow() - StrandedAfter, Job, ct);

    public async Task<string?> UpkeepAsync(CancellationToken ct) => await QueueStrandedAsync(ct).ConfigureAwait(false) is > 0 and var stranded
        ? $"{stranded} page(s) left PENDING without their fetch job were queued"
        : null;

    public async Task<JobOutcome> RunAsync(JobAttempt attempt, CancellationToken ct)
    {
        if (JobPayload.Read<PageJob>(attempt.Payload) is not { Url: not null } page) return new JobOutcome.DeadLetter(JobOutcome.InvalidPayload);
        await FetchAsync(page, attempt.JobId, attempt.LastAttempt, attempt.BeforeWrite, ct, attempt.Due).ConfigureAwait(false);
        return new JobOutcome.Done();
    }

    public JobOutcome? Outcome(Exception e) => e switch
    {
        StageAnswerMissingException => new JobOutcome.Retry(StageAnswerMissingException.Code),
        PageFetchRetryException retry => new JobOutcome.Retry(retry.Message),
        _ => null,
    };

    public async Task FetchAsync(PageJob job, JobId jobId, bool lastAttempt, Func<Task> beforeWrite, CancellationToken ct, DateTimeOffset? deadline = null)
    {
        var stored = await store.GetAsync(job.PageId, ct).ConfigureAwait(false) ?? throw new InvalidOperationException($"Page {job.PageId} is not stored");
        if (StoredByJob(stored, jobId)) return;
        var fetched = stored.Page.JudgmentId is { } judgment ? await FetchAsync(judgment, ct).ConfigureAwait(false) : await pages.FetchAsync(new Uri(job.Url), ct).ConfigureAwait(false);
        if (fetched.Transient && (!lastAttempt || fetched.Problem == JudgmentProblems.SourceClosed)) throw new PageFetchRetryException(fetched.Problem!);
        var fetchedAt = clock.GetUtcNow();
        var published = PageReadings.Published(fetched, fetchedAt);
        var reading = await reader.ReadAsync(stored.Page, fetched, fetchedAt, published, lastAttempt, deadline, ct).ConfigureAwait(false);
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
        await store.SaveAsync(stored with { Page = outcome, JobId = jobId }, ct).ConfigureAwait(false);
    }

    private Task<PageFetch> FetchAsync(JudgmentId judgment, CancellationToken ct) =>
        judgments?.FetchAsync(judgment, ct) ?? Task.FromResult(new PageFetch(null, null, null, null, null, JudgmentProblems.NotConfigured, Transient: true));

    private static bool StoredByJob(PageUnderJob stored, JobId jobId) =>
        stored.JobId == jobId && stored.Page.Status is PageStatus.Read or PageStatus.Refused;
}

public sealed class PageFetchRetryException : Exception
{
    public PageFetchRetryException(string problem) : base(problem) { }
}

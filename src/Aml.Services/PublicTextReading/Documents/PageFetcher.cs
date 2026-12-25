using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Aml.Contracts.Json;
using Aml.Core.PublicTextReading.Documents;
using Aml.Core.SharedKernel.Ids;
using Aml.Services.Jobs;
using Aml.Services.Ports;
using Aml.Services.PublicTextReading.Stages;

namespace Aml.Services.PublicTextReading.Documents;

public sealed record PageJob(DocumentId DocumentId, string Url);

public sealed class PageFetcher(IDocumentStore store, IWebPages webPages, DocumentReader reader, TimeProvider clock, IPublicJudgments? judgments = null) : IJobHandler
{
    public string JobType => JobTypes.FetchPage;

    public static readonly TimeSpan StrandedAfter = TimeSpan.FromMinutes(1);

    internal static NewJob Job(DocumentReceipt document)
    {
        var key = $"{JobTypes.FetchPage}:{document.DocumentId}:{document.RequestedAt.UtcDateTime.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)}";
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(key));
        return new NewJob(new JobId(new Guid(hash.AsSpan(0, 16)).ToString()), JobTypes.FetchPage, new BatchId(new Guid(hash.AsSpan(16, 16)).ToString()), new IdempotencyKey(key),
            JsonSerializer.Serialize(new PageJob(document.DocumentId, document.Url), AmlJson.Options));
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
        var stored = await store.GetAsync(job.DocumentId, ct).ConfigureAwait(false) ?? throw new InvalidOperationException($"Page {job.DocumentId} is not stored");
        if (StoredByJob(stored, jobId)) return;
        var fetched = stored.Record.JudgmentId is { } judgment ? await FetchAsync(judgment, ct).ConfigureAwait(false) : await webPages.FetchAsync(new Uri(job.Url), ct).ConfigureAwait(false);
        if (fetched.Retryable && (!lastAttempt || fetched.Problem == JudgmentProblems.SourceClosed)) throw new PageFetchRetryException(fetched.Problem!);
        var fetchedAt = clock.GetUtcNow();
        var published = DocumentReadings.Published(fetched, fetchedAt);
        var reading = await reader.ReadAsync(stored.Record, fetched, fetchedAt, published, lastAttempt, deadline, ct).ConfigureAwait(false);
        var outcome = stored.Record with
        {
            Status = reading is not null ? DocumentStatus.Read : fetched.Retryable ? DocumentStatus.Failed : DocumentStatus.Refused,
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
            PageJudgment = reading?.PageJudgment,
        };
        ct.ThrowIfCancellationRequested();
        await beforeWrite().ConfigureAwait(false);
        await store.SaveAsync(stored with { Record = outcome, JobId = jobId }, ct).ConfigureAwait(false);
    }

    private Task<PageFetch> FetchAsync(JudgmentId judgment, CancellationToken ct) =>
        judgments?.FetchAsync(judgment, ct) ?? Task.FromResult(new PageFetch(null, null, null, null, null, JudgmentProblems.NotConfigured, Retryable: true));

    private static bool StoredByJob(DocumentUnderJob stored, JobId jobId) =>
        stored.JobId == jobId && stored.Record.Status is DocumentStatus.Read or DocumentStatus.Refused;
}

public sealed class PageFetchRetryException : Exception
{
    public PageFetchRetryException(string problem) : base(problem) { }
}

using Aml.Core.PublicTextReading.Documents;
using Aml.Core.PublicTextReading.NewsModels.Asking;
using Aml.Services.Ports;
using Aml.Services.PublicTextReading;
using Aml.Services.PublicTextReading.Documents;

namespace Aml.Tests;

public static class PublicDocumentsTestExtensions
{
    public static Task<IReadOnlyList<DocumentReceipt>> SubmitAsync(this IPublicDocuments documents, IReadOnlyList<string> canonicalUrls, bool transient, CancellationToken ct) =>
        (transient ? ((LocalDocuments)documents).TransientReceiver : documents).SubmitAsync(canonicalUrls, ct);

    public static async Task<DocumentReceipt> SubmitOneAsync(this IPublicDocuments documents, string canonicalUrl, bool transient, CancellationToken ct) =>
        Assert.Single(await documents.SubmitAsync([canonicalUrl], transient, ct));

    public static async Task<DocumentRecord> SubmittedDocumentAsync(this LocalDocuments documents, string canonicalUrl, bool transient, CancellationToken ct) =>
        (await documents.GetAsync((await documents.SubmitOneAsync(canonicalUrl, transient, ct)).DocumentId, ct))!;
}

public sealed class LocalDocuments(IDocumentStore store, Func<Uri, CancellationToken, Task<PageFetch>> fetch, TimeProvider clock,
    INewsModel? newsModel = null, IPageAssessor? pageAssessor = null, PageAssessmentObserver? observeAssessment = null) : IPublicDocuments
{
    public DocumentReceiver Receiver { get; } = new(store, clock);

    public DocumentReceiver TransientReceiver { get; } = new(store, clock, transient: true);

    public PageFetcher Fetcher { get; } = new(store, new FakeWebPages(fetch),
        new DocumentReader(newsModel, pageAssessor is null ? null : new(pageAssessor, clock, observeAssessment)), clock);

    public Task<IReadOnlyList<DocumentReceipt>> SubmitAsync(IReadOnlyList<string> canonicalUrls, CancellationToken ct) => Receiver.SubmitAsync(canonicalUrls, ct);

    public Task<DocumentRecord?> GetAsync(DocumentId documentId, CancellationToken ct) => Receiver.GetAsync(documentId, ct);

    public async Task<DocumentId> ReadNowAsync(string canonicalUrl, bool transient, CancellationToken ct, DateTimeOffset? deadline = null)
    {
        var receipt = await this.SubmitOneAsync(canonicalUrl, transient, ct);
        Assert.Equal(DocumentStatus.Pending, receipt.Status);
        await FetchAsync(new PageJob(receipt.DocumentId, canonicalUrl), (await StoredAsync(receipt.DocumentId, ct)).JobId, lastAttempt: true, () => Task.CompletedTask, ct, deadline);
        return receipt.DocumentId;
    }

    public async Task<DocumentUnderJob> StoredAsync(DocumentId documentId, CancellationToken ct) => (await store.GetAsync(documentId, ct))!;

    public IAsyncEnumerable<SettledDocument> GetAllAsync(IReadOnlyList<DocumentId> documentIds, TimeSpan wait, CancellationToken ct) =>
        Receiver.GetAllAsync(documentIds, wait, ct);

    public Task RunBoundAsync(CancellationToken ct) =>
        store.RemoveExpiredAsync(clock.GetUtcNow() - DocumentReceiver.TransientFor, ct);

    public Task FetchAsync(PageJob job, JobId? jobId, bool lastAttempt, Func<Task> beforeWrite, CancellationToken ct, DateTimeOffset? deadline = null) =>
        Fetcher.FetchAsync(job, new(jobId!, lastAttempt, deadline, beforeWrite), ct);
}

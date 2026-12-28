using Aml.Core.PublicTextReading.Documents;
using Aml.Core.PublicTextReading.NewsModels.Asking;
using Aml.Core.PublicTextReading.Stages;
using Aml.Services.Ports;
using Aml.Services.PublicTextReading;
using Aml.Services.PublicTextReading.Documents;

namespace Aml.Tests;

public static class PublicDocumentsTestExtensions
{
    public static Task<IReadOnlyList<DocumentReceipt>> SubmitAsync(this IPublicDocuments documents, IReadOnlyList<string> canonicalUrls, bool transient, CancellationToken ct) =>
        !transient ? documents.SubmitAsync(canonicalUrls, ct)
        : ((documents as LocalDocuments)?.Receiver ?? (DocumentReceiver)documents).SubmitTransientAsync(canonicalUrls, ct);

    public static async Task<DocumentReceipt> SubmitOneAsync(this IPublicDocuments documents, string canonicalUrl, bool transient, CancellationToken ct) =>
        Assert.Single(await documents.SubmitAsync([canonicalUrl], transient, ct));

    public static async Task<DocumentRecord> SubmittedDocumentAsync(this IPublicDocuments documents, string canonicalUrl, bool transient, CancellationToken ct) =>
        (await documents.GetAsync((await documents.SubmitOneAsync(canonicalUrl, transient, ct)).DocumentId, ct))!;
}

public sealed class LocalDocuments(IDocumentStore store, Func<Uri, CancellationToken, Task<PageFetch>> fetch, TimeProvider clock,
    INewsModel? newsModel = null, IEnumerable<IStageReader>? stageReaders = null,
    StageReaderObserver? observeStageReader = null, StageCallObserver? observeStageCall = null,
    IPageJudge? pageJudge = null, PageJudgmentObserver? observeJudgment = null) : IPublicDocuments
{
    public DocumentReceiver Receiver { get; } = new(store, clock);

    public PageFetcher Fetcher { get; } = new(store, new FakeWebPages(fetch),
        new DocumentReader(clock, newsModel, stageReaders, new(observeStageReader, observeStageCall),
            pageJudge is null ? null : new(pageJudge, clock, observeJudgment)), clock);

    public Task<IReadOnlyList<DocumentReceipt>> SubmitAsync(IReadOnlyList<string> canonicalUrls, CancellationToken ct) => Receiver.SubmitAsync(canonicalUrls, ct);

    public Task<DocumentRecord?> GetAsync(DocumentId documentId, CancellationToken ct) => Receiver.GetAsync(documentId, ct);

    public async Task<DocumentUnderJob> StoredAsync(DocumentId documentId, CancellationToken ct) => (await store.GetAsync(documentId, ct))!;

    public IAsyncEnumerable<SettledDocument> GetAllAsync(IReadOnlyList<DocumentId> documentIds, TimeSpan wait, CancellationToken ct) =>
        Receiver.GetAllAsync(documentIds, wait, ct);

    public Task RunBoundAsync(CancellationToken ct) =>
        store.SubmittedAsync([], transient: true, new(clock.GetUtcNow() - DocumentReceiver.TransientFor, clock.GetUtcNow()), ct);

    public Task FetchAsync(PageJob job, JobId? jobId, bool lastAttempt, Func<Task> beforeWrite, CancellationToken ct, DateTimeOffset? deadline = null) =>
        Fetcher.FetchAsync(job, new(jobId!, lastAttempt, deadline, beforeWrite), ct);
}

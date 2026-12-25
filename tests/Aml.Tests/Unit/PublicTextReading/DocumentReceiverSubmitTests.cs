using Aml.Core.PublicTextReading.Documents;
using Aml.Services.Ports;
using Aml.Services.PublicTextReading.Documents;

namespace Aml.Tests.Unit.PublicTextReading;

[Unit(typeof(DocumentReceiver))]
public class DocumentReceiverSubmitTests
{
    private const string Url = "https://news.example.test/a/1";
    private static readonly DateTimeOffset T0 = new(2026, 12, 5, 0, 0, 0, TimeSpan.Zero);

    private sealed class Store(DocumentReceipt queued) : IDocumentStore
    {
        public Task<DocumentUnderJob?> GetAsync(DocumentId documentId, CancellationToken ct) => throw new NotSupportedException();

        public Task<IReadOnlyList<DocumentUnderJob>> GetAllAsync(IReadOnlyList<DocumentId> documentIds, CancellationToken ct) => throw new NotSupportedException();

        public Task<IReadOnlyList<DocumentReceipt>> GetReceiptsAsync(IReadOnlyList<DocumentId> documentIds, CancellationToken ct) => throw new NotSupportedException();

        public Task<IReadOnlyList<StoredDocument>> SubmittedAsync(IReadOnlyList<DocumentId> documentIds, bool transient, DateTimeOffset now, DateTimeOffset before, CancellationToken ct) =>
            Task.FromResult<IReadOnlyList<StoredDocument>>([]);

        public Task<IReadOnlyList<DocumentReceipt>> QueueAsync(IReadOnlyList<(DocumentReceipt Document, NewJob Job)> documents, bool transient, CancellationToken ct) =>
            Task.FromResult<IReadOnlyList<DocumentReceipt>>([queued]);

        public Task<bool> SaveAsync(DocumentUnderJob stored, CancellationToken ct) => throw new NotSupportedException();

        public Task<int> QueueStrandedAsync(DateTimeOffset before, Func<DocumentReceipt, NewJob> job, CancellationToken ct) => throw new NotSupportedException();
    }

    [Fact]
    public async Task A_document_the_day_s_job_left_is_answered_as_that_job_left_it()
    {
        var document = new DocumentReceipt(DocumentId.Of(Url), Url, DocumentStatus.Failed, T0, FetchedAt: T0);
        var documents = new DocumentReceiver(new Store(document), new ManualTimeProvider(T0));

        Assert.Equal(document, Assert.Single(await documents.SubmitAsync([Url], transient: false, TestContext.Current.CancellationToken)));
    }
}

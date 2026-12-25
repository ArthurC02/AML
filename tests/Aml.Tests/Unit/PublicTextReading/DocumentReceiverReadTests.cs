using Aml.Core.PublicTextReading.Documents;
using Aml.Services.Ports;
using Aml.Services.PublicTextReading.Documents;

namespace Aml.Tests.Unit.PublicTextReading;

[Unit(typeof(DocumentReceiver))]
public class DocumentReceiverReadTests
{
    private static readonly DateTimeOffset T0 = new(2026, 12, 5, 0, 0, 0, TimeSpan.Zero);

    private static DocumentId Id(int n) => DocumentId.Parse(n.ToString("x64", System.Globalization.CultureInfo.InvariantCulture));

    private static DocumentRecord Document(DocumentId id, DocumentStatus status) =>
        new(id, $"https://news.example.test/{id.ToString()[^4..]}", status, T0, Problem: status is DocumentStatus.Refused or DocumentStatus.Failed ? "ROBOTS_DISALLOWED" : null,
            FetchedAt: status == DocumentStatus.Pending ? null : T0);

    private sealed class Store : IDocumentStore
    {
        public Dictionary<DocumentId, DocumentRecord> Documents { get; } = [];

        public Task<IReadOnlyList<DocumentUnderJob>> GetAllAsync(IReadOnlyList<DocumentId> documentIds, CancellationToken ct) =>
            Task.FromResult<IReadOnlyList<DocumentUnderJob>>([.. documentIds.Where(Documents.ContainsKey).Select(id => new DocumentUnderJob(Documents[id], new JobId("j-1"), new BatchId("b-1")))]);

        public Task<IReadOnlyList<DocumentReceipt>> GetReceiptsAsync(IReadOnlyList<DocumentId> documentIds, CancellationToken ct) => throw new NotSupportedException();

        public Task<DocumentUnderJob?> GetAsync(DocumentId documentId, CancellationToken ct) => throw new NotSupportedException();
        public Task<IReadOnlyList<StoredDocument>> SubmittedAsync(IReadOnlyList<DocumentId> documentIds, bool transient, DateTimeOffset now, DateTimeOffset before, CancellationToken ct) => throw new NotSupportedException();
        public Task<IReadOnlyList<DocumentReceipt>> QueueAsync(IReadOnlyList<(DocumentReceipt Document, NewJob Job)> documents, bool transient, CancellationToken ct) => throw new NotSupportedException();
        public Task<bool> SaveAsync(DocumentUnderJob stored, CancellationToken ct) => throw new NotSupportedException();
        public Task<int> QueueStrandedAsync(DateTimeOffset before, Func<DocumentReceipt, NewJob> job, CancellationToken ct) => throw new NotSupportedException();
    }

    [Fact]
    public async Task Stored_documents_and_unknown_ids_come_at_once_in_order_and_the_read_ends_with_none_pending()
    {
        var ct = TestContext.Current.CancellationToken;
        var store = new Store();
        foreach (var (n, status) in new[] { (1, DocumentStatus.Read), (3, DocumentStatus.Refused), (4, DocumentStatus.Failed) }) store.Documents[Id(n)] = Document(Id(n), status);

        var read = await new DocumentReceiver(store, new ManualTimeProvider(T0)).GetAllAsync([Id(1), Id(2), Id(3), Id(4), Id(1)], TimeSpan.FromSeconds(30), ct).ToListAsync(ct);

        Assert.Equal([(Id(1), (DocumentStatus?)DocumentStatus.Read), (Id(2), null), (Id(3), DocumentStatus.Refused), (Id(4), DocumentStatus.Failed)],
            read.Select(p => (p.DocumentId, p.Record?.Status)));
    }
}

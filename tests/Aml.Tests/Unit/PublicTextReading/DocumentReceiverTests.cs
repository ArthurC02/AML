using Aml.Core.PublicTextReading.Documents;
using Aml.Services.Ports;
using Aml.Services.PublicTextReading.Documents;

namespace Aml.Tests.Unit.PublicTextReading;

[Unit(typeof(DocumentReceiver))]
public class DocumentReceiverTests
{
    private const string Url = "https://news.example.test/a/1";
    private static readonly DateTimeOffset T0 = new(2026, 12, 5, 0, 0, 0, TimeSpan.Zero);

    private static DocumentId Id(int n) => DocumentId.Parse(n.ToString("x64", System.Globalization.CultureInfo.InvariantCulture));

    private sealed class Store : IDocumentStore
    {
        public Dictionary<DocumentId, DocumentRecord> Documents { get; } = [];
        public List<StoredDocument> Submitted { get; } = [];
        public DocumentReceipt? LeftByTheJob { get; init; }
        public List<DocumentReceipt> Queued { get; } = [];

        public Task<IReadOnlyList<DocumentUnderJob>> GetAllAsync(IReadOnlyList<DocumentId> documentIds, CancellationToken ct) =>
            Task.FromResult<IReadOnlyList<DocumentUnderJob>>([.. documentIds.Where(Documents.ContainsKey).Select(id => new DocumentUnderJob(Documents[id], new JobId("j-1"), new BatchId("b-1")))]);

        public Task<IReadOnlyList<StoredDocument>> SubmittedAsync(IReadOnlyList<DocumentId> documentIds, bool transient, DateTimeOffset now, CancellationToken ct) =>
            Task.FromResult<IReadOnlyList<StoredDocument>>(Submitted);

        public Task<IReadOnlyList<DocumentReceipt>> QueueAsync(IReadOnlyList<(DocumentReceipt Document, NewJob Job)> documents, bool transient, CancellationToken ct)
        {
            Queued.AddRange(documents.Select(p => p.Document));
            return Task.FromResult<IReadOnlyList<DocumentReceipt>>(LeftByTheJob is { } left ? [left] : [.. documents.Select(p => p.Document)]);
        }

        public Task<DocumentUnderJob?> GetAsync(DocumentId documentId, CancellationToken ct) => throw new NotSupportedException();
        public Task<int> RemoveExpiredAsync(DateTimeOffset requestedBefore, CancellationToken ct) => throw new NotSupportedException();
        public Task<bool> SaveAsync(DocumentUnderJob stored, CancellationToken ct) => throw new NotSupportedException();
        public Task<int> QueueStrandedAsync(DateTimeOffset before, Func<DocumentReceipt, NewJob> job, CancellationToken ct) => throw new NotSupportedException();
    }

    [Fact]
    public async Task Stored_documents_and_unknown_ids_come_at_once_in_order_and_the_read_ends_with_none_pending()
    {
        var ct = TestContext.Current.CancellationToken;
        var store = new Store();
        foreach (var (n, status) in new[] { (1, DocumentStatus.Read), (3, DocumentStatus.Refused), (4, DocumentStatus.Failed) })
            store.Documents[Id(n)] = new(Id(n), $"https://news.example.test/{n}", status, T0, FetchedAt: T0);

        var read = await new DocumentReceiver(store, new ManualTimeProvider(T0)).GetAllAsync([Id(1), Id(2), Id(3), Id(4), Id(1)], TimeSpan.FromSeconds(30), ct).ToListAsync(ct);

        Assert.Equal([(Id(1), (DocumentStatus?)DocumentStatus.Read), (Id(2), null), (Id(3), DocumentStatus.Refused), (Id(4), DocumentStatus.Failed)],
            read.Select(p => (p.DocumentId, p.Record?.Status)));
    }

    [Theory]
    [InlineData(true, false, DocumentStatus.Read, 86_400, false)]
    [InlineData(true, false, DocumentStatus.Read, 400 * 86_400, false)]
    [InlineData(true, false, DocumentStatus.Failed, 86_399, false)]
    [InlineData(true, false, DocumentStatus.Failed, 86_400, true)]
    [InlineData(true, false, DocumentStatus.Refused, 86_400, true)]
    [InlineData(true, true, DocumentStatus.Refused, 86_399, false)]
    [InlineData(true, true, DocumentStatus.Refused, 86_400, true)]
    [InlineData(true, true, DocumentStatus.Failed, 86_399, false)]
    [InlineData(true, true, DocumentStatus.Failed, 86_400, true)]
    [InlineData(false, true, DocumentStatus.Read, 86_399, false)]
    [InlineData(false, true, DocumentStatus.Read, 86_400, true)]
    [InlineData(true, false, DocumentStatus.Pending, -1, true)]
    [InlineData(false, true, DocumentStatus.Pending, -1, true)]
    [InlineData(true, false, DocumentStatus.Read, -1, true)]
    public async Task A_kept_document_read_is_reused_whatever_its_age_any_other_within_a_day(bool kept, bool transient, DocumentStatus status, int secondsOld, bool queued)
    {
        var now = T0.AddSeconds(Math.Max(secondsOld, 0));
        var document = new DocumentReceipt(DocumentId.Of(Url), Url, status, T0, FetchedAt: secondsOld < 0 ? null : T0);
        var store = new Store { Submitted = { new StoredDocument(document, kept) } };
        var documents = new DocumentReceiver(store, new ManualTimeProvider(now), transient);

        var answer = Assert.Single(await documents.SubmitAsync([Url], TestContext.Current.CancellationToken));

        Assert.Equal(queued ? new DocumentReceipt(document.DocumentId, Url, DocumentStatus.Pending, now) : document, answer);
        Assert.Equal(queued ? 1 : 0, store.Queued.Count);
    }

    [Fact]
    public async Task A_document_the_day_s_job_left_is_answered_as_that_job_left_it()
    {
        var document = new DocumentReceipt(DocumentId.Of(Url), Url, DocumentStatus.Failed, T0, FetchedAt: T0);
        var documents = new DocumentReceiver(new Store { LeftByTheJob = document }, new ManualTimeProvider(T0));

        Assert.Equal(document, Assert.Single(await documents.SubmitAsync([Url], TestContext.Current.CancellationToken)));
    }
}

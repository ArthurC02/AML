using Aml.Core.PublicTextReading.Documents;
using Aml.Services.Ports;
using Aml.Services.PublicTextReading.Documents;

namespace Aml.Tests.Architecture.PublicTextReading;

[Architecture(typeof(DocumentReceiver))]
public class DocumentReceiverDayBoundTests
{
    private const string Url = "https://news.example.test/a/1";
    private static readonly DateTimeOffset T0 = new(2026, 12, 5, 0, 0, 0, TimeSpan.Zero);

    private sealed class Store(StoredDocument stored) : IDocumentStore
    {
        public List<DocumentReceipt> Queued { get; } = [];

        public Task<DocumentUnderJob?> GetAsync(DocumentId documentId, CancellationToken ct) => throw new NotSupportedException();

        public Task<IReadOnlyList<DocumentUnderJob>> GetAllAsync(IReadOnlyList<DocumentId> documentIds, CancellationToken ct) => throw new NotSupportedException();

        public Task<IReadOnlyList<DocumentReceipt>> GetReceiptsAsync(IReadOnlyList<DocumentId> documentIds, CancellationToken ct) => throw new NotSupportedException();

        public Task<IReadOnlyList<StoredDocument>> SubmittedAsync(IReadOnlyList<DocumentId> documentIds, bool transient, DateTimeOffset now, DateTimeOffset before, CancellationToken ct) =>
            Task.FromResult<IReadOnlyList<StoredDocument>>([stored]);

        public Task<IReadOnlyList<DocumentReceipt>> QueueAsync(IReadOnlyList<(DocumentReceipt Document, NewJob Job)> documents, bool transient, CancellationToken ct)
        {
            Queued.AddRange(documents.Select(p => p.Document));
            return Task.FromResult<IReadOnlyList<DocumentReceipt>>([.. documents.Select(p => p.Document)]);
        }

        public Task<bool> SaveAsync(DocumentUnderJob stored, CancellationToken ct) => throw new NotSupportedException();

        public Task<int> QueueStrandedAsync(DateTimeOffset before, Func<DocumentReceipt, NewJob> job, CancellationToken ct) => throw new NotSupportedException();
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
        var store = new Store(new StoredDocument(document, kept));
        var documents = new DocumentReceiver(store, new ManualTimeProvider(now));

        var answer = Assert.Single(await documents.SubmitAsync([Url], transient, TestContext.Current.CancellationToken));

        Assert.Equal(queued ? new DocumentReceipt(document.DocumentId, Url, DocumentStatus.Pending, now) : document, answer);
        Assert.Equal(queued ? 1 : 0, store.Queued.Count);
    }

}

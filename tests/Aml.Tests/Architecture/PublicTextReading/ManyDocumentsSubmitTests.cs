using Aml.Core.PublicTextReading.Documents;
using Aml.Services.Ports;
using Aml.Services.PublicTextReading.Documents;
using Dapper;

namespace Aml.Tests.Architecture.PublicTextReading;

[Architecture(typeof(DocumentReceiver))]
public sealed class ManyDocumentsSubmitTests : FetchedPagesTestBase
{
    [Fact]
    public async Task Two_submits_of_one_url_at_once_queue_one_job()
    {
        var ct = TestContext.Current.CancellationToken;
        var documents = Documents();

        var both = await Task.WhenAll(Task.Run(() => documents.SubmitOneAsync(Url, transient: false, ct), ct), Task.Run(() => documents.SubmitOneAsync(Url, transient: false, ct), ct));

        Assert.Equal([DocumentStatus.Pending, DocumentStatus.Pending], both.Select(s => s.Status));
        await using var c = await _db.OpenAsync(ct);
        Assert.Equal(1, await c.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM job WHERE job_type = 'FETCH_PAGE'"));
    }

    private sealed class CountingStore(IDocumentStore inner) : IDocumentStore
    {
        public List<string> Calls { get; } = [];

        public Task<DocumentUnderJob?> GetAsync(DocumentId documentId, CancellationToken ct) { Calls.Add(nameof(GetAsync)); return inner.GetAsync(documentId, ct); }
        public Task<IReadOnlyList<DocumentUnderJob>> GetAllAsync(IReadOnlyList<DocumentId> documentIds, CancellationToken ct) { Calls.Add(nameof(GetAllAsync)); return inner.GetAllAsync(documentIds, ct); }
        public Task<IReadOnlyList<StoredDocument>> SubmittedAsync(IReadOnlyList<DocumentId> documentIds, bool transient, DateTimeOffset now, CancellationToken ct)
        {
            Calls.Add(nameof(SubmittedAsync));
            return inner.SubmittedAsync(documentIds, transient, now, ct);
        }
        public Task<int> RemoveExpiredAsync(DateTimeOffset requestedBefore, CancellationToken ct) { Calls.Add(nameof(RemoveExpiredAsync)); return inner.RemoveExpiredAsync(requestedBefore, ct); }
        public Task<IReadOnlyList<DocumentReceipt>> QueueAsync(IReadOnlyList<(DocumentReceipt Document, NewJob Job)> documents, bool transient, CancellationToken ct)
        {
            Calls.Add(nameof(QueueAsync));
            return inner.QueueAsync(documents, transient, ct);
        }
        public Task<bool> SaveAsync(DocumentUnderJob stored, CancellationToken ct) { Calls.Add(nameof(SaveAsync)); return inner.SaveAsync(stored, ct); }
        public Task<int> QueueStrandedAsync(DateTimeOffset before, Func<DocumentReceipt, NewJob> job, CancellationToken ct) { Calls.Add(nameof(QueueStrandedAsync)); return inner.QueueStrandedAsync(before, job, ct); }
    }

    [Fact]
    public async Task One_request_of_500_stored_kept_documents_costs_one_store_call()
    {
        var ct = TestContext.Current.CancellationToken;
        string[] urls = [.. Enumerable.Range(1, 500).Select(i => $"https://news.example.test/many/{i}")];
        Assert.Equal(500, (await Documents().SubmitAsync(urls, transient: false, ct)).Count(p => p.Status == DocumentStatus.Pending));
        await using (var c = await _db.OpenAsync(ct))
            await c.ExecuteAsync("UPDATE document SET status = 'READ', fetched_at = requested_at, main_text = 'x', content_hash = 'h', published_on_source = 'MISSING'");
        _clock.Advance(TimeSpan.FromDays(30));
        var store = new CountingStore(_documents);
        var documents = new LocalDocuments(store, (_, _) => throw new NotSupportedException(), _clock);

        var answered = await documents.SubmitAsync(urls, transient: false, ct);

        Assert.Equal(["SubmittedAsync"], store.Calls);
        Assert.Equal((500, 500), (answered.Count(p => p.Status == DocumentStatus.Read), await PageJobsAsync(ct)));
    }

    [Fact]
    public async Task The_store_reads_any_number_of_ids_in_lists_of_500()
    {
        var ct = TestContext.Current.CancellationToken;
        string[] urls = [.. Enumerable.Range(1, 1000).Select(i => $"https://news.example.test/many/{i}")];
        await Documents().SubmitAsync(urls, transient: false, ct);
        DocumentId[] ids = [.. urls.Select(DocumentId.Of), .. Enumerable.Range(1, 200).Select(i => DocumentId.Parse(i.ToString("x64", System.Globalization.CultureInfo.InvariantCulture)))];

        var found = await _documents.GetAllAsync(ids, ct);
        var receipts = await _documents.SubmittedAsync(ids, transient: false, _clock.GetUtcNow(), ct);

        var stored = urls.Select(u => DocumentId.Of(u).ToString()).Order(StringComparer.Ordinal);
        Assert.Equal(stored, found.Select(p => p.Record.DocumentId.ToString()).Order(StringComparer.Ordinal));
        Assert.Equal(stored, receipts.Select(p => p.Document.DocumentId.ToString()).Order(StringComparer.Ordinal));
    }
}

using System.Text.Json;
using Aml.Core.PublicTextReading.Documents;
using Aml.Infra.PublicTextReading.GoogleCloud.Documents;
using Aml.Infra.PublicTextReading.Persistence;
using Aml.Services.Ports;
using Aml.Services.PublicTextReading.Documents;

namespace Aml.Tests.Integration.PublicTextReading;

[Integration(typeof(DocumentStore), typeof(CloudDocumentStore))]
public sealed class DocumentStoreRulesTests : IDisposable
{
    public enum Store { Database, Bucket }

    private const string Url = "https://news.example.test/a/1", Other = "https://news.example.test/a/2";
    private static readonly DateTimeOffset T0 = new(2026, 11, 4, 0, 0, 0, TimeSpan.Zero);
    private static readonly DocumentId Id = DocumentId.Of(Url);

    private readonly ManualTimeProvider _clock = new(T0);
    private readonly TestDatabase _db = new();
    private readonly CloudStandIn _cloud;

    public DocumentStoreRulesTests() => _cloud = new(_clock);

    public void Dispose()
    {
        _db.Dispose();
        _cloud.Dispose();
    }

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private (IDocumentStore Store, LocalDocuments Documents) Open(Store store)
    {
        IDocumentStore opened = store == Store.Database ? new DocumentStore(_db.Db) : _cloud.Store();
        return (opened, new(opened, (u, _) => Task.FromResult(new PageFetch(u.AbsoluteUri, "text/html", "h", "標題", "被告王大明涉嫌詐欺，遭臺北地檢署提起公訴。")), _clock,
            new FakeNewsModel(new Dictionary<string, string> { ["王大明"] = "PER-Suspect" }, ("王大明", "提起公訴", "Indictment", .9f))));
    }

    private static async Task ReadNowAsync(LocalDocuments documents, string url, bool transient)
    {
        var queued = await documents.SubmittedDocumentAsync(url, transient, Ct);
        await documents.FetchAsync(new PageJob(queued.DocumentId, url), (await documents.StoredAsync(queued.DocumentId, Ct)).JobId, lastAttempt: true, () => Task.CompletedTask, Ct);
    }

    private static async Task<bool> KeptAsync(IDocumentStore store) =>
        Assert.Single(await store.SubmittedAsync([Id], transient: true, DateTimeOffset.MinValue, Ct)).Kept;

    [Theory]
    [InlineData(Store.Database)]
    [InlineData(Store.Bucket)]
    public async Task A_document_submitted_twice_a_day_is_one_document_under_one_job_and_read_back_whole(Store kind)
    {
        var (store, documents) = Open(kind);
        var first = Assert.Single(await documents.SubmitAsync([Url], transient: false, Ct));
        var pending = await documents.StoredAsync(Id, Ct);
        var job = PageFetcher.Job(first);
        _clock.Advance(TimeSpan.FromHours(1));
        await documents.SubmitAsync([Url], transient: false, Ct);

        Assert.Equal(new DocumentReceipt(Id, Url, DocumentStatus.Pending, T0), first);
        Assert.Equal(new DocumentUnderJob(new DocumentRecord(Id, Url, DocumentStatus.Pending, T0), job.JobId), pending);
        Assert.Equal(pending, await documents.StoredAsync(Id, Ct));

        await ReadNowAsync(documents, Url, transient: false);
        var read = await documents.StoredAsync(Id, Ct);
        Assert.Equal((DocumentStatus.Read, T0, _clock.GetUtcNow(), "h", "標題", "被告王大明涉嫌詐欺，遭臺北地檢署提起公訴。", "王大明"),
            (read.Record.Status, read.Record.RequestedAt, read.Record.FetchedAt!.Value, read.Record.ContentHash, read.Record.Title, read.Record.Text, Assert.Single(read.Record.Persons!).Name));
        Assert.Contains(read.EventScores!.Answers.Values, scores => scores.GetValueOrDefault("Indictment") == .9f);
        Assert.Equal([new DocumentReceipt(Id, Url, DocumentStatus.Read, T0, FetchedAt: _clock.GetUtcNow())], await documents.SubmitAsync([Url], transient: false, Ct));
        Assert.Equal(JsonSerializer.Serialize(read, AmlJson.Options), JsonSerializer.Serialize(Assert.Single(await store.GetAllAsync([Id, DocumentId.Of(Other)], Ct)), AmlJson.Options));
        Assert.Null(await store.GetAsync(DocumentId.Of(Other), Ct));
    }

    [Theory]
    [InlineData(Store.Database, false, true, false, true)]
    [InlineData(Store.Database, true, false, false, true)]
    [InlineData(Store.Database, true, false, true, true)]
    [InlineData(Store.Database, true, true, true, false)]
    [InlineData(Store.Bucket, false, true, false, true)]
    [InlineData(Store.Bucket, true, false, false, true)]
    [InlineData(Store.Bucket, true, false, true, true)]
    [InlineData(Store.Bucket, true, true, true, false)]
    public async Task Kept_wins_over_transient(Store kind, bool firstTransient, bool secondTransient, bool readBetween, bool kept)
    {
        var (store, documents) = Open(kind);
        if (readBetween) await ReadNowAsync(documents, Url, firstTransient);
        else await documents.SubmitAsync([Url], firstTransient, Ct);

        await documents.SubmitAsync([Url], secondTransient, Ct);

        Assert.Equal(kept, await KeptAsync(store));
    }

    [Theory]
    [InlineData(Store.Database, DocumentStatus.Read, false)]
    [InlineData(Store.Database, DocumentStatus.Refused, false)]
    [InlineData(Store.Database, DocumentStatus.Failed, true)]
    [InlineData(Store.Bucket, DocumentStatus.Read, false)]
    [InlineData(Store.Bucket, DocumentStatus.Refused, false)]
    [InlineData(Store.Bucket, DocumentStatus.Failed, true)]
    public async Task An_outcome_is_stored_only_under_the_document_s_job_and_never_over_a_final_one(Store kind, DocumentStatus outcome, bool again)
    {
        var (store, documents) = Open(kind);
        await documents.SubmitAsync([Url], transient: false, Ct);
        var queued = await documents.StoredAsync(Id, Ct);
        DocumentUnderJob Ended(DocumentStatus status, string? problem) => queued with { Record = queued.Record with { Status = status, Problem = problem, FetchedAt = T0 } };

        Assert.False(await store.SaveAsync(Ended(outcome, "ANOTHER") with { JobId = new JobId("another") }, Ct));
        Assert.True(await store.SaveAsync(Ended(outcome, "FIRST"), Ct));
        Assert.Equal(again, await store.SaveAsync(Ended(DocumentStatus.Refused, "SECOND"), Ct));

        var stored = (await documents.StoredAsync(Id, Ct)).Record;
        Assert.Equal((again ? DocumentStatus.Refused : outcome, again ? "SECOND" : "FIRST", T0), (stored.Status, stored.Problem, stored.RequestedAt));
        Assert.False(await store.SaveAsync(Ended(outcome, null) with { Record = Ended(outcome, null).Record with { DocumentId = DocumentId.Of(Other) } }, Ct));
    }

    [Theory]
    [InlineData(Store.Database)]
    [InlineData(Store.Bucket)]
    public async Task A_document_another_search_submits_again_is_held_from_that_request(Store kind)
    {
        var (store, documents) = Open(kind);
        await ReadNowAsync(documents, Url, transient: true);
        _clock.Advance(DocumentReceiver.TransientFor - TimeSpan.FromTicks(1));
        var receipt = Assert.Single(await documents.SubmitAsync([Url], transient: true, Ct));

        _clock.Advance(DocumentReceiver.TransientFor - TimeSpan.FromTicks(1));
        await documents.RunBoundAsync(Ct);
        var held = await store.GetAsync(Id, Ct);
        _clock.Advance(TimeSpan.FromTicks(1));
        await documents.RunBoundAsync(Ct);

        Assert.Equal((new DocumentReceipt(Id, Url, DocumentStatus.Read, T0, FetchedAt: T0), T0), (receipt, held!.Record.RequestedAt));
        Assert.Null(await store.GetAsync(Id, Ct));
        Assert.Equal(DocumentStatus.Pending, Assert.Single(await documents.SubmitAsync([Url], transient: true, Ct)).Status);
    }

    [Theory]
    [InlineData(Store.Database, true, true, 0, true)]
    [InlineData(Store.Database, true, true, -1, false)]
    [InlineData(Store.Database, true, false, 0, false)]
    [InlineData(Store.Database, false, true, 0, false)]
    [InlineData(Store.Bucket, true, true, 0, true)]
    [InlineData(Store.Bucket, true, true, -1, false)]
    [InlineData(Store.Bucket, true, false, 0, false)]
    [InlineData(Store.Bucket, false, true, 0, false)]
    public async Task A_transient_document_goes_at_its_bound_once_read(Store kind, bool transient, bool read, int ticks, bool removed)
    {
        var (store, documents) = Open(kind);
        if (read) await ReadNowAsync(documents, Url, transient);
        else await documents.SubmitAsync([Url], transient, Ct);
        _clock.Advance(DocumentReceiver.TransientFor + TimeSpan.FromTicks(ticks));

        await documents.RunBoundAsync(Ct);

        Assert.Equal(removed, await store.GetAsync(Id, Ct) is null);
    }

    [Theory]
    [InlineData(Store.Database)]
    [InlineData(Store.Bucket)]
    public async Task A_document_submitted_again_a_day_later_is_under_the_new_job_and_its_bound_starts_anew(Store kind)
    {
        var (store, documents) = Open(kind);
        await documents.SubmitAsync([Url], transient: true, Ct);
        var earlier = await documents.StoredAsync(Id, Ct);
        _clock.Advance(DocumentReceiver.MaxAge);
        var again = Assert.Single(await documents.SubmitAsync([Url], transient: true, Ct));
        var later = await documents.StoredAsync(Id, Ct);

        Assert.Equal(new DocumentReceipt(Id, Url, DocumentStatus.Pending, T0 + DocumentReceiver.MaxAge), again);
        Assert.NotEqual(earlier.JobId, later.JobId);
        Assert.False(await store.SaveAsync(earlier with { Record = earlier.Record with { Status = DocumentStatus.Refused } }, Ct));
        Assert.True(await store.SaveAsync(later with { Record = later.Record with { Status = DocumentStatus.Refused, Problem = "P", FetchedAt = _clock.GetUtcNow() } }, Ct));
        _clock.Advance(DocumentReceiver.TransientFor - TimeSpan.FromTicks(1));
        await documents.RunBoundAsync(Ct);
        Assert.NotNull(await store.GetAsync(Id, Ct));
        _clock.Advance(TimeSpan.FromTicks(1));
        await documents.RunBoundAsync(Ct);
        Assert.Null(await store.GetAsync(Id, Ct));
    }

    [Theory]
    [InlineData(Store.Database)]
    [InlineData(Store.Bucket)]
    public async Task Many_documents_are_answered_each_at_its_place(Store kind)
    {
        var (store, documents) = Open(kind);
        string[] urls = [.. Enumerable.Range(1, 40).Select(i => $"https://news.example.test/many/{i}")];

        var answered = await documents.SubmitAsync(urls, transient: true, Ct);

        Assert.Equal(urls, answered.Select(p => p.Url));
        Assert.Equal(urls.Order(StringComparer.Ordinal), (await store.GetAllAsync([.. urls.Select(DocumentId.Of)], Ct)).Select(p => p.Record.Url).Order(StringComparer.Ordinal));
        _clock.Advance(DocumentReceiver.MaxAge);
        await Task.WhenAll((await store.GetAllAsync([.. urls.Select(DocumentId.Of)], Ct)).Select(p => store.SaveAsync(p with { Record = p.Record with { Status = DocumentStatus.Refused, Problem = "P" } }, Ct)));
        await documents.RunBoundAsync(Ct);
        Assert.Empty(await store.GetAllAsync([.. urls.Select(DocumentId.Of)], Ct));
    }
}

using System.Net;
using System.Text.Json;
using Aml.Core.PublicTextReading.Documents;
using Aml.Core.PublicTextReading.ProcedureEvents;
using Aml.Core.PublicTextReading.Stages;
using Aml.Core.SharedKernel;
using Aml.Infra.PublicTextReading.Web;
using Aml.Services.Jobs;
using Aml.Services.Ports;
using Aml.Services.PublicTextReading.Documents;
using Dapper;

namespace Aml.Tests.Integration.PublicTextReading;

[Integration(typeof(DocumentReceiver), typeof(PageFetcher))]
public sealed class DocumentTests : FetchedPagesTestBase
{
    [Fact]
    public async Task A_received_url_is_queued_with_its_job_then_read_and_stored_with_its_persons()
    {
        var ct = TestContext.Current.CancellationToken;
        var documents = Documents();
        var receipt = await documents.SubmitOneAsync(Url, transient: false, ct);
        Assert.Equal(new DocumentReceipt(DocumentId.Of(Url), Url, DocumentStatus.Pending, T0), receipt);
        var queued = (await documents.GetAsync(receipt.DocumentId, ct))!;

        await using (var c = await _db.OpenAsync(ct))
            Assert.Equal($"{{\"documentId\":\"{queued.DocumentId}\",\"url\":\"{Url}\"}}", await c.QuerySingleAsync<string>("SELECT payload FROM job WHERE job_id = @id", new { id = (await documents.StoredAsync(queued.DocumentId, ct)).JobId!.ToString() }));

        Assert.Equal(1, await Worker(documents).RunOnceAsync(ct));
        var document = (await documents.GetAsync(queued.DocumentId, ct))!;
        Assert.Equal((DocumentStatus.Read, (string?)null, Url, "text/html", T0), (document.Status, document.Problem, document.FinalUrl, document.MediaType, document.FetchedAt));
        Assert.Equal("被告王大明（男，45歲）涉嫌詐欺，遭臺北地檢署提起公訴。", document.Text);
        var wang = Assert.Single(document.Persons!);
        Assert.Equal(($"WEB:{queued.DocumentId}-1", "王大明", 45, LegalStage.Indicted), (wang.ProfileKey.ToString(), wang.Name, wang.StatedAge, wang.Stage));
        AssertReadByTheRules(document);
        Assert.Null(document.PageJudgment);

        var item = Assert.Single((await Batches(_clock).GetAsync((await documents.StoredAsync(queued.DocumentId, ct)).BatchId!, ct))!.Items);
        Assert.Equal((JobStatus.Succeeded, (CaseId?)null, (int?)null), (item.Status, item.CaseId, item.AnalysisRevision));
    }

    private static void AssertReadByTheRules(DocumentRecord document) =>
        Assert.Equal(JsonSerializer.Serialize(DocumentReadings.Read(new(document.DocumentId, document.Text!), null, []), AmlJson.Options),
            JsonSerializer.Serialize(new DocumentReading(document.Persons!, document.OtherEvents!, document.Model), AmlJson.Options));

    [Fact]
    public async Task A_court_table_row_reaches_the_news_reading_for_the_document()
    {
        var ct = TestContext.Current.CancellationToken;
        const string name = "張文華";
        const string row = name + " 詐欺罪\n有期徒刑三年";
        Serve(Url, HttpStatusCode.OK, $"""
            <meta charset="utf-8"><article><p>法院公布審理結果，量刑內容與適用罪名詳列於下表。</p>
            <table><tr><th>被告</th><th>宣告罪名</th><th>宣告刑</th></tr>
            <tr><td>{name}</td><td>詐欺罪</td><td><p>有期徒刑三年</p></td></tr></table></article>
            """);
        var model = new FakeNewsModel(new Dictionary<string, string> { [name] = "PER-Suspect" }, (name, row, "Conviction", .9f));
        var documents = new LocalDocuments(_documents, (url, token) => WebPages.ReadAsync(_fetcher, url, token), _clock, model);
        var queued = await documents.SubmittedDocumentAsync(Url, transient: false, ct);

        await documents.FetchAsync(new PageJob(queued.DocumentId, Url), (await documents.StoredAsync(queued.DocumentId, ct)).JobId!, lastAttempt: true, () => Task.CompletedTask, ct);

        var document = (await documents.GetAsync(queued.DocumentId, ct))!;
        var person = Assert.Single(document.Model!.Entities);
        var ev = Assert.Single(person.Events);
        Assert.Equal((DocumentStatus.Read, name, NewsEventType.Conviction, row), (document.Status, person.Name, ev.Type, ev.Quote));
    }

    [Theory]
    [InlineData("<meta property='article:published_time' content='2026-11-03T08:00:00+08:00'>", "2026-11-03", "METADATA")]
    [InlineData("<meta property='article:published_time' content='2026-11-09'>", null, "MISSING")]
    [InlineData("", null, "MISSING")]
    [InlineData("<meta property='article:modified_time' content='2026-11-02'>", "2026-11-02", "UPDATE_DATE")]
    public async Task A_document_s_publication_date_is_stored_with_its_source_and_one_after_the_fetch_is_missing(string head, string? on, string source)
    {
        var ct = TestContext.Current.CancellationToken;
        Serve(Url, HttpStatusCode.OK, Article.Replace("<body>", $"<head>{head}</head><body>", StringComparison.Ordinal));
        var documents = Documents();
        var queued = await documents.SubmittedDocumentAsync(Url, transient: false, ct);

        Assert.Equal(1, await Worker(documents).RunOnceAsync(ct));

        var document = (await documents.GetAsync(queued.DocumentId, ct))!;
        Assert.Equal((on, (PublicationSource?)EnumCodes.ParseCode<PublicationSource>(source), T0), (document.PublishedOn?.ToString(), document.PublishedOnSource, document.FetchedAt));
    }

    [Theory]
    [InlineData("<meta property='article:published_time' content='2026-11-03T08:00:00+08:00'>", "2026-11-02")]
    [InlineData("<meta property='article:modified_time' content='2026-11-02'>", null)]
    public async Task A_relative_date_in_a_stored_document_event_resolves_against_the_document_s_publication_date(string head, string? dateValue)
    {
        var ct = TestContext.Current.CancellationToken;
        Serve(Url, HttpStatusCode.OK, $"<html><head>{head}</head><body><article><p>被告王大明昨日遭臺北地檢署提起公訴。</p></article></body></html>");
        var documents = Documents();
        var queued = await documents.SubmittedDocumentAsync(Url, transient: false, ct);

        Assert.Equal(1, await Worker(documents).RunOnceAsync(ct));

        var e = Assert.Single(Assert.Single((await documents.GetAsync(queued.DocumentId, ct))!.Persons!).Events).Event;
        Assert.Equal((NewsEventType.Indictment, "昨日", dateValue), (e.Type, e.Date, e.DateValue?.ToString()));
    }

    [Fact]
    public async Task A_page_is_judged_and_the_judgment_stored_and_read_back_with_the_persons_unchanged()
    {
        var ct = TestContext.Current.CancellationToken;
        var judge = new RecordingPageJudge(new PageJudgeAnswer(PageCategory.Crime, true, [new PageParty("王大明", PagePartyKind.Person), new PageParty("林志強", PagePartyKind.Person)]));
        var documents = Judged(judge);
        var queued = (await documents.SubmittedDocumentAsync(Url, transient: false, ct));

        Assert.Equal(1, await Worker(documents).RunOnceAsync(ct));

        var document = (await documents.GetAsync(queued.DocumentId, ct))!;
        var judgment = document.PageJudgment!;
        Assert.Equal((PageJudgmentStatus.Judged, (PageCategory?)PageCategory.Crime, false, (PageTier?)PageTier.Key, "fake:0123456789ab"),
            (judgment.Status, judgment.Category, judgment.Organised, judgment.Tier, judgment.Version));
        Assert.Equal([new PageParty("王大明", PagePartyKind.Person)], judgment.Parties);
        Assert.Equal(["被告王大明（男，45歲）涉嫌詐欺，遭臺北地檢署提起公訴。"], judge.Sent);
        Assert.Equal([new BatchOptions().Timeout - PageJudging.Margin], judge.Limits);
        Assert.Equal([(queued.DocumentId, 1, PageJudgmentStatus.Judged)], _judgments);
        AssertReadByTheRules(document);
    }
}

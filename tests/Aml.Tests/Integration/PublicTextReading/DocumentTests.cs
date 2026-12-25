using System.Net;
using System.Text;
using System.Text.Json;
using Aml.Core.Cases;
using Aml.Core.PublicTextReading.Documents;
using Aml.Core.PublicTextReading.ProcedureEvents;
using Aml.Core.PublicTextReading.Stages;
using Aml.Core.SharedKernel;
using Aml.Infra.PublicTextReading.Persistence;
using Aml.Infra.PublicTextReading.Web;
using Aml.Infra.PublicTextReading.Web.Fetch;
using Aml.Services.Cases.CaseJobs;
using Aml.Services.Jobs;
using Aml.Services.Ports;
using Aml.Services.PublicTextReading.Documents;
using Dapper;

namespace Aml.Tests.Integration.PublicTextReading;

[Integration(typeof(DocumentReceiver), typeof(PageFetcher))]
public sealed class DocumentTests : ServiceTestBase
{
    private const string Url = "https://news.example.test/a/1";
    private const string Article = "<html><body><article><p>被告王大明（男，45歲）涉嫌詐欺，遭臺北地檢署提起公訴。</p></article></body></html>";

    private readonly DocumentStore _documents;
    private readonly ManualTimeProvider _clock = new(T0);
    private readonly Dictionary<string, (HttpStatusCode Status, string Type, byte[] Body)> _web = new(StringComparer.Ordinal);
    private readonly WebStub _stub;
    private readonly PoliteFetcher _fetcher;

    public DocumentTests()
    {
        _documents = new DocumentStore(_db);
        _stub = new WebStub(u => u.AbsolutePath == "/robots.txt" ? (HttpStatusCode.NotFound, "text/plain", [])
            : _web.TryGetValue(u.AbsoluteUri, out var reply) ? reply : (HttpStatusCode.NotFound, "text/html", []));
        _fetcher = new PoliteFetcher("test-agent", TimeSpan.Zero, WebStub.Dns(), _stub, _clock);
        Serve(Url, HttpStatusCode.OK, Article);
    }

    private void Serve(string url, HttpStatusCode status, string html) => _web[url] = (status, "text/html", Encoding.UTF8.GetBytes(html));

    private LocalDocuments Documents(params IStageReader[] stageReaders) =>
        new(_documents, (url, ct) => WebPages.ReadAsync(_fetcher, url, ct), _clock, stageReaders: stageReaders);

    private readonly List<(DocumentId DocumentId, int Pieces, PageJudgmentStatus Status)> _judgments = [];

    private LocalDocuments Judged(IPageJudge judge) =>
        new(_documents, (url, ct) => WebPages.ReadAsync(_fetcher, url, ct), _clock, pageJudge: judge,
            observeJudgment: (documentId, pieces, judgment, _) => _judgments.Add((documentId, pieces, judgment.Status)));

    private CaseAnalysisJob Analyses() => new(_caseService, new Aml.Infra.Cases.Txt.TxtCaseReader());

    private JobDispatcher Worker(LocalDocuments documents, int maxAttempts = 3) =>
        new(_jobs, new BatchOptions { MaxAttempts = maxAttempts, RetryDelay = TimeSpan.Zero }, _clock, Analyses(), documents.Fetcher);

    [Fact]
    public async Task A_job_type_the_host_has_no_service_for_is_dead_lettered_as_JOB_NOT_ON_THIS_HOST()
    {
        var ct = TestContext.Current.CancellationToken;
        var options = new BatchOptions { RetryDelay = TimeSpan.Zero };
        var documents = Documents();
        var queued = await documents.SubmittedDocumentAsync(Url, transient: false, ct);
        var bankInPlatformMode = new JobDispatcher(_jobs, options, _clock, Analyses());
        Assert.Equal(1, await bankInPlatformMode.RunOnceAsync(ct));

        var platform = new JobDispatcher(_jobs, options, _clock, Documents().Fetcher);
        var batches = new BatchService(_jobs, _clock);
        var submitted = await batches.SubmitAsync([new BatchItemRequest("s-1", "e-1", CaseFiles())], ct);
        Assert.Equal(1, await platform.RunOnceAsync(ct));

        foreach (var batchId in new[] { (await documents.StoredAsync(queued.DocumentId, ct)).BatchId!, submitted.BatchId })
        {
            var batch = (await batches.GetAsync(batchId, ct))!;
            Assert.Equal((0, 0, 0, 1), (batch.Pending, batch.Running, batch.Succeeded, batch.DeadLetter));
            var item = Assert.Single(batch.Items);
            Assert.Equal((JobStatus.DeadLetter, "JOB_NOT_ON_THIS_HOST", 1, (CaseId?)null), (item.Status, item.ErrorCode, item.AttemptCount, item.CaseId));
        }
        Assert.Empty(_stub.Requested);
        Assert.Empty(await _cases.SearchAsync(new CaseQuery("s-1", new TriggerEventId("e-1")), null, 10, ct));
    }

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
        Assert.Equal(JsonSerializer.Serialize(DocumentReadings.Read(queued.DocumentId, document.Text!, null, []), AmlJson.Options),
            JsonSerializer.Serialize(new DocumentReading(document.Persons!, document.OtherEvents!, document.Model), AmlJson.Options));
        Assert.Null(document.PageJudgment);

        var item = Assert.Single((await Batches(_clock).GetAsync((await documents.StoredAsync(queued.DocumentId, ct)).BatchId!, ct))!.Items);
        Assert.Equal((JobStatus.Succeeded, (CaseId?)null, (int?)null), (item.Status, item.CaseId, item.AnalysisRevision));
    }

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
    public async Task A_kept_submit_of_a_transient_document_read_is_reused_and_keeps_it()
    {
        var ct = TestContext.Current.CancellationToken;
        var documents = Documents();
        await ReadNowAsync(documents, Url, transient: true, ct);
        _clock.Advance(TimeSpan.FromHours(1));
        var read = new DocumentReceipt(DocumentId.Of(Url), Url, DocumentStatus.Read, T0, FetchedAt: T0);

        Assert.Equal(read, await documents.SubmitOneAsync(Url, transient: false, ct));
        _clock.Advance(TimeSpan.FromDays(30));

        Assert.Equal((read, 1), (await documents.SubmitOneAsync(Url, transient: false, ct), await PageJobsAsync(ct)));
    }

    [Fact]
    public async Task Many_urls_in_one_request_are_answered_in_order_and_only_the_new_ones_are_queued()
    {
        var ct = TestContext.Current.CancellationToken;
        const string Second = "https://news.example.test/a/2", Third = "https://news.example.test/a/3";
        Serve(Second, HttpStatusCode.OK, Article);
        Serve(Third, HttpStatusCode.OK, Article);
        var documents = Documents();
        await ReadNowAsync(documents, Url, transient: false, ct);
        string?[] urls = [Second, Url, "ftp://news.example.test/x", Third, Second + "#top", null];

        var first = await documents.ReceiveAsync(urls, ct);

        Assert.Equal(new (DocumentStatus?, string?)[] { (DocumentStatus.Pending, null), (DocumentStatus.Read, null), (null, "not http or https"), (DocumentStatus.Pending, null), (DocumentStatus.Pending, null), (null, "no URL") },
            first.Select(r => (r.Receipt?.Status, r.Rule)));
        Assert.Equal((first[0].Receipt, DocumentId.Of(Second), 3), (first[4].Receipt, first[4].Receipt!.DocumentId, await PageJobsAsync(ct)));
        var again = await documents.ReceiveAsync(urls, ct);
        Assert.Equal(first, again);
        Assert.Equal(3, await PageJobsAsync(ct));

        while (await Worker(documents).RunOnceAsync(ct) > 0) { }
        var settled = await documents.ReceiveAsync(urls, ct);
        Assert.Equal(new DocumentStatus?[] { DocumentStatus.Read, DocumentStatus.Read, null, DocumentStatus.Read, DocumentStatus.Read, null }, settled.Select(r => r.Receipt?.Status));
    }

    [Fact]
    public async Task A_dead_document_job_rerun_leaves_the_document_failed_until_it_stores_its_outcome()
    {
        var ct = TestContext.Current.CancellationToken;
        var documents = Documents();
        var queued = await documents.StoredAsync((await documents.SubmitOneAsync(Url, transient: false, ct)).DocumentId, ct);
        await new JobDispatcher(_jobs, new BatchOptions(), _clock, Analyses()).RunOnceAsync(ct);

        Assert.Equal(1, await _jobs.RerunAsync(queued.BatchId!, _clock.GetUtcNow(), ct));
        var pending = (await documents.GetAsync(queued.Record.DocumentId, ct))!;
        Assert.Equal((DocumentStatus.Failed, "JOB_NOT_ON_THIS_HOST"), (pending.Status, pending.Problem));
        Assert.Equal(DocumentStatus.Failed, (await documents.SubmitOneAsync(Url, transient: false, ct)).Status);

        Assert.Equal(1, await Worker(documents).RunOnceAsync(ct));

        var stored = await documents.StoredAsync(queued.Record.DocumentId, ct);
        Assert.Equal((DocumentStatus.Read, (string?)null, queued.JobId, "王大明"), (stored.Record.Status, stored.Record.Problem, stored.JobId, Assert.Single(stored.Record.Persons!).Name));
        Assert.Equal(JobStatus.Succeeded, Assert.Single(await _jobs.ListItemsAsync(queued.BatchId!, ct)).Status);
    }

    [Fact]
    public async Task A_fetch_page_job_whose_payload_cannot_be_read_is_dead_lettered()
    {
        var ct = TestContext.Current.CancellationToken;
        await _jobs.EnqueueAsync("j1", JobTypes.FetchPage, "b1", "k1", "{\"documentId\":null}", T0, ct);
        await Worker(Documents()).RunOnceAsync(ct);
        var item = Assert.Single(await _jobs.ListItemsAsync(new("b1"), ct));
        Assert.Equal((JobStatus.DeadLetter, "INVALID_PAYLOAD"), (item.Status, item.ErrorCode));
    }

    [Fact]
    public async Task A_page_is_judged_and_the_judgment_stored_and_read_back_with_the_persons_unchanged()
    {
        var ct = TestContext.Current.CancellationToken;
        var judge = new PageJudge(new PageJudgeAnswer(PageCategory.Crime, true, [new PageParty("王大明", PagePartyKind.Person), new PageParty("林志強", PagePartyKind.Person)]));
        var documents = Judged(judge);
        var queued = (await documents.SubmittedDocumentAsync(Url, transient: false, ct));

        Assert.Equal(1, await Worker(documents).RunOnceAsync(ct));

        var document = (await documents.GetAsync(queued.DocumentId, ct))!;
        var judgment = document.PageJudgment!;
        Assert.Equal((PageJudgmentStatus.Judged, (PageCategory?)PageCategory.Crime, false, (PageTier?)PageTier.Key, "fake:0123456789ab"),
            (judgment.Status, judgment.Category, judgment.Organised, judgment.Tier, judgment.Version));
        Assert.Equal([new PageParty("王大明", PagePartyKind.Person)], judgment.Parties);
        Assert.Equal(["被告王大明（男，45歲）涉嫌詐欺，遭臺北地檢署提起公訴。"], judge.Sent);
        Assert.Equal([new BatchOptions().Timeout - DocumentReader.JudgmentMargin], judge.Limits);
        Assert.Equal([(queued.DocumentId, 1, PageJudgmentStatus.Judged)], _judgments);
        Assert.Equal(JsonSerializer.Serialize(DocumentReadings.Read(queued.DocumentId, document.Text!, null, []), AmlJson.Options),
            JsonSerializer.Serialize(new DocumentReading(document.Persons!, document.OtherEvents!, document.Model), AmlJson.Options));
    }

    private static async Task<DocumentId> ReadNowAsync(LocalDocuments documents, string url, bool transient, CancellationToken ct)
    {
        var queued = await documents.SubmittedDocumentAsync(url, transient, ct);
        await documents.FetchAsync(new PageJob(queued.DocumentId, url), (await documents.StoredAsync(queued.DocumentId, ct)).JobId!, lastAttempt: true, () => Task.CompletedTask, ct);
        return queued.DocumentId;
    }

    private async Task<int> PageJobsAsync(CancellationToken ct)
    {
        await using var c = await _db.OpenAsync(ct);
        return await c.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM job WHERE job_type = 'FETCH_PAGE'");
    }

    [Fact]
    public async Task A_removed_document_s_jobs_of_every_day_go_and_no_other_document_s_job()
    {
        var ct = TestContext.Current.CancellationToken;
        var documents = Documents();
        var documentId = await ReadNowAsync(documents, Url, transient: true, ct);
        var otherId = DocumentId.Of("https://news.example.test/a/2");
        await _jobs.EnqueueAsync("j-earlier", JobTypes.FetchPage, "b-earlier", $"{JobTypes.FetchPage}:{documentId}:2026-11-03", "{}", T0, ct);
        await _jobs.EnqueueAsync("j-other", JobTypes.FetchPage, "b-other", $"{JobTypes.FetchPage}:{otherId}:2026-11-04", "{}", T0, ct);
        await using (var c = await _db.OpenAsync(ct))
            await c.ExecuteAsync("UPDATE job SET status = 'DEAD_LETTER' WHERE job_id = 'j-earlier'");
        Assert.Equal(3, await PageJobsAsync(ct));

        _clock.Advance(DocumentReceiver.TransientFor);
        await documents.RunBoundAsync(ct);

        await using var db = await _db.OpenAsync(ct);
        Assert.Equal(["j-other"], await db.QueryAsync<string>("SELECT job_id FROM job WHERE job_type = 'FETCH_PAGE'"));
    }

    private static readonly string[] TwoIds = ["a", "b"];

    [Theory]
    [InlineData("Document.RequestAgain", "SEARCH document USING INDEX sqlite_autoindex_document_1 (document_id=?)")]
    [InlineData("Document.RemoveExpiredDocuments", "SEARCH document USING INDEX sqlite_autoindex_document_1 (document_id=?)")]
    [InlineData("Document.ExpiredTransientDocuments", "SEARCH document USING INDEX ix_document_last_request (last_requested_at<?)")]
    [InlineData("Document.StrandedDocuments", "SEARCH p USING COVERING INDEX ix_document_pending (requested_at<?)|CORRELATED SCALAR SUBQUERY 1|SEARCH j USING COVERING INDEX sqlite_autoindex_job_1 (job_id=?)")]
    public async Task Each_removal_and_the_upkeep_read_the_document_table_through_an_index(string statement, string plan)
    {
        var ct = TestContext.Current.CancellationToken;
        await using var c = await _db.OpenAsync(ct);

        var rows = await c.QueryAsync("EXPLAIN QUERY PLAN " + _db.Sql[statement], new { documentIds = TwoIds, before = "x", now = "x" });

        Assert.Equal(plan, string.Join('|', rows.Select(r => (string)((IDictionary<string, object>)r)["detail"])));
    }

    private sealed class PageJudge(PageJudgeAnswer answer) : IPageJudge
    {
        public List<string> Sent { get; } = [];
        public List<TimeSpan> Limits { get; } = [];

        public string Version => "fake:0123456789ab";

        public Task<PageJudgeAnswer?> JudgeAsync(string text, TimeSpan timeout, CancellationToken ct)
        {
            Sent.Add(text);
            Limits.Add(timeout);
            return Task.FromResult<PageJudgeAnswer?>(answer);
        }
    }
}

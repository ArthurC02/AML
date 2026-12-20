using System.Net;
using System.Text;
using System.Text.Json;
using Aml.Core.Cases;
using Aml.Core.PublicTextReading.Pages;
using Aml.Core.PublicTextReading.ProcedureEvents;
using Aml.Core.PublicTextReading.Stages;
using Aml.Core.SharedKernel;
using Aml.Infra.PublicTextReading.Persistence;
using Aml.Infra.PublicTextReading.Web;
using Aml.Infra.PublicTextReading.Web.Fetch;
using Aml.Services.Cases.CaseJobs;
using Aml.Services.Jobs;
using Aml.Services.Ports;
using Aml.Services.PublicTextReading.Pages;
using Dapper;

namespace Aml.Tests.Integration.PublicTextReading;

/// <summary>
/// Pages received by URL on SQLite (external-sources.md#received-url-source-2): the page record and its FETCH_PAGE job
/// queued together, and the job run by the batch worker through the polite fetcher (pages from memory).
/// </summary>
[Integration(typeof(PageReceiver), typeof(PageFetcher))]
public sealed class PageTests : ServiceTestBase
{
    private const string Url = "https://news.example.test/a/1";
    private const string Article = "<html><body><article><p>被告王大明（男，45歲）涉嫌詐欺，遭臺北地檢署提起公訴。</p></article></body></html>";

    private readonly PageStore _pages;
    private readonly ManualTimeProvider _clock = new(T0);
    private readonly Dictionary<string, (HttpStatusCode Status, string Type, byte[] Body)> _web = new(StringComparer.Ordinal);
    private readonly WebStub _stub;
    private readonly PoliteFetcher _fetcher;

    public PageTests()
    {
        _pages = new PageStore(_db);
        _stub = new WebStub(u => u.AbsolutePath == "/robots.txt" ? (HttpStatusCode.NotFound, "text/plain", [])
            : _web.TryGetValue(u.AbsoluteUri, out var reply) ? reply : (HttpStatusCode.NotFound, "text/html", []));
        _fetcher = new PoliteFetcher("test-agent", TimeSpan.Zero, WebStub.Dns(), _stub, _clock);
        Serve(Url, HttpStatusCode.OK, Article);
    }

    private void Serve(string url, HttpStatusCode status, string html) => _web[url] = (status, "text/html", Encoding.UTF8.GetBytes(html));

    private LocalPages Pages(params IStageReader[] stageReaders) =>
        new(_pages, (url, ct) => WebPages.ReadAsync(_fetcher, url, ct), _clock, stageReaders: stageReaders);

    // Each page judgment as the host's log is told it: the page, the pieces asked, the outcome.
    private readonly List<(PageId PageId, int Pieces, PageJudgmentStatus Status)> _judgments = [];

    private LocalPages Judged(IPageJudge judge) =>
        new(_pages, (url, ct) => WebPages.ReadAsync(_fetcher, url, ct), _clock, pageJudge: judge,
            observeJudgment: (pageId, pieces, judgment, _) => _judgments.Add((pageId, pieces, judgment.Status)));

    private CaseAnalysisJob Analyses() => new(_caseService, new Aml.Infra.Cases.Txt.TxtCaseReader());

    private JobDispatcher Worker(LocalPages pages, int maxAttempts = 3) =>
        new(_jobs, new BatchOptions { MaxAttempts = maxAttempts, RetryDelay = TimeSpan.Zero }, _clock, Analyses(), pages.Fetcher);

    // Each host runs the job types it has the services for (pipeline-api-and-batch.md#durable-batch-execution): a FETCH_PAGE
    // job left on the bank host after the switch to Platform:Url (no page service), and a Case job on the platform (no Case
    // service), are dead-lettered at once, not run.
    [Fact]
    public async Task A_job_type_the_host_has_no_service_for_is_dead_lettered_as_JOB_NOT_ON_THIS_HOST()
    {
        var ct = TestContext.Current.CancellationToken;
        var options = new BatchOptions { RetryDelay = TimeSpan.Zero };
        var pages = Pages();
        var queued = await pages.SubmittedPageAsync(Url, transient: false, ct);
        var bankInPlatformMode = new JobDispatcher(_jobs, options, _clock, Analyses());
        Assert.Equal(1, await bankInPlatformMode.RunOnceAsync(ct));

        var platform = new JobDispatcher(_jobs, options, _clock, Pages().Fetcher);
        var batches = new BatchService(_jobs, _clock);
        var submitted = await batches.SubmitAsync([new BatchItemRequest("s-1", "e-1", CaseFiles())], ct);
        Assert.Equal(1, await platform.RunOnceAsync(ct));

        foreach (var batchId in new[] { (await pages.StoredAsync(queued.PageId, ct)).BatchId!, submitted.BatchId })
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
        var pages = Pages();
        var receipt = await pages.SubmitOneAsync(Url, transient: false, ct);
        Assert.Equal(new PageReceipt(PageId.Of(Url), Url, PageStatus.Pending, T0), receipt);
        var queued = (await pages.GetAsync(receipt.PageId, ct))!;

        // The payload names the page and its URL, nothing else.
        await using (var c = await _db.OpenAsync(ct))
            Assert.Equal($"{{\"pageId\":\"{queued.PageId}\",\"url\":\"{Url}\"}}", await c.QuerySingleAsync<string>("SELECT payload FROM job WHERE job_id = @id", new { id = (await pages.StoredAsync(queued.PageId, ct)).JobId!.ToString() }));

        Assert.Equal(1, await Worker(pages).RunOnceAsync(ct));
        var page = (await pages.GetAsync(queued.PageId, ct))!;
        Assert.Equal((PageStatus.Read, (string?)null, Url, "text/html", T0), (page.Status, page.Problem, page.FinalUrl, page.MediaType, page.FetchedAt));
        Assert.Equal("被告王大明（男，45歲）涉嫌詐欺，遭臺北地檢署提起公訴。", page.Text);
        var wang = Assert.Single(page.Persons!);
        Assert.Equal(($"WEB:{queued.PageId}-1", "王大明", 45, LegalStage.Indicted), (wang.ProfileKey.ToString(), wang.Name, wang.StatedAge, wang.Stage));
        // Stored and read back whole.
        Assert.Equal(JsonSerializer.Serialize(PageReadings.Read(queued.PageId, page.Text!, null, []), AmlJson.Options),
            JsonSerializer.Serialize(new PageReading(page.Persons!, page.OtherEvents!, page.Model), AmlJson.Options));
        Assert.Null(page.Judgment); // no judge configured: not judged, which is not UNANSWERED

        var item = Assert.Single((await Batches(_clock).GetAsync((await pages.StoredAsync(queued.PageId, ct)).BatchId!, ct))!.Items);
        Assert.Equal((JobStatus.Succeeded, (CaseId?)null, (int?)null), (item.Status, item.CaseId, item.AnalysisRevision));
    }

    [Fact]
    public async Task A_court_table_row_reaches_the_news_reading_for_the_page()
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
        var pages = new LocalPages(_pages, (url, token) => WebPages.ReadAsync(_fetcher, url, token), _clock, model);
        var queued = await pages.SubmittedPageAsync(Url, transient: false, ct);

        await pages.FetchAsync(new PageJob(queued.PageId, Url), (await pages.StoredAsync(queued.PageId, ct)).JobId!, lastAttempt: true, () => Task.CompletedTask, ct);

        var page = (await pages.GetAsync(queued.PageId, ct))!;
        var person = Assert.Single(page.Model!.Entities);
        var ev = Assert.Single(person.Events);
        Assert.Equal((PageStatus.Read, name, NewsEventType.Conviction, row), (page.Status, person.Name, ev.Type, ev.Quote));
    }

    [Theory]
    // T0 is 2026-11-04: a date after the fetch is invalid, so MISSING, as is none; never the fetch time.
    [InlineData("<meta property='article:published_time' content='2026-11-03T08:00:00+08:00'>", "2026-11-03", "METADATA")]
    [InlineData("<meta property='article:published_time' content='2026-11-09'>", null, "MISSING")]
    [InlineData("", null, "MISSING")]
    // No publication date stated: the update date stands in and is stored and read back as UPDATE_DATE.
    [InlineData("<meta property='article:modified_time' content='2026-11-02'>", "2026-11-02", "UPDATE_DATE")]
    public async Task A_page_s_publication_date_is_stored_with_its_source_and_one_after_the_fetch_is_missing(string head, string? on, string source)
    {
        var ct = TestContext.Current.CancellationToken;
        Serve(Url, HttpStatusCode.OK, Article.Replace("<body>", $"<head>{head}</head><body>", StringComparison.Ordinal));
        var pages = Pages();
        var queued = await pages.SubmittedPageAsync(Url, transient: false, ct);

        Assert.Equal(1, await Worker(pages).RunOnceAsync(ct));

        var page = (await pages.GetAsync(queued.PageId, ct))!;
        Assert.Equal((on, (PublicationSource?)EnumCodes.ParseCode<PublicationSource>(source), T0), (page.PublishedOn?.ToString(), page.PublishedOnSource, page.FetchedAt));
    }

    // A relative date resolves against the publication date (watchlist-and-adverse-information.md#news-digest, slots), as in
    // the digest of a Case that reads the page; an update date is no report date, and without one it stays null.
    [Theory]
    [InlineData("<meta property='article:published_time' content='2026-11-03T08:00:00+08:00'>", "2026-11-02")]
    [InlineData("<meta property='article:modified_time' content='2026-11-02'>", null)]
    [InlineData("", null)]
    public async Task A_relative_date_in_a_stored_page_event_resolves_against_the_page_s_publication_date(string head, string? dateValue)
    {
        var ct = TestContext.Current.CancellationToken;
        Serve(Url, HttpStatusCode.OK, $"<html><head>{head}</head><body><article><p>被告王大明昨日遭臺北地檢署提起公訴。</p></article></body></html>");
        var pages = Pages();
        var queued = await pages.SubmittedPageAsync(Url, transient: false, ct);

        Assert.Equal(1, await Worker(pages).RunOnceAsync(ct));

        var e = Assert.Single(Assert.Single((await pages.GetAsync(queued.PageId, ct))!.Persons!).Events).Event;
        Assert.Equal((NewsEventType.Indictment, "昨日", dateValue), (e.Type, e.Date, e.DateValue?.ToString()));
    }

    // A kept submit of a transient page READ within the day is reused, and the keep runs before the read: the page is kept
    // from then on, answered as stored a month later, never fetched again.
    [Fact]
    public async Task A_kept_submit_of_a_transient_page_read_is_reused_and_keeps_it()
    {
        var ct = TestContext.Current.CancellationToken;
        var pages = Pages();
        await ReadNowAsync(pages, Url, transient: true, ct);
        _clock.Advance(TimeSpan.FromHours(1));
        var read = new PageReceipt(PageId.Of(Url), Url, PageStatus.Read, T0, FetchedAt: T0);

        Assert.Equal(read, await pages.SubmitOneAsync(Url, transient: false, ct));
        _clock.Advance(TimeSpan.FromDays(30));

        Assert.Equal((read, 1), (await pages.SubmitOneAsync(Url, transient: false, ct), await PageJobsAsync(ct)));
    }

    // One request of many URLs (readUrls, POST /api/pages): each URL answered at its place, a stored page as stored, a new one
    // queued, a URL breaking a rule by the rule, the same URL twice one page; asked again, nothing more is queued; once the
    // fetches have ended, the same request answers every page READ.
    [Fact]
    public async Task Many_urls_in_one_request_are_answered_in_order_and_only_the_new_ones_are_queued()
    {
        var ct = TestContext.Current.CancellationToken;
        const string Second = "https://news.example.test/a/2", Third = "https://news.example.test/a/3";
        Serve(Second, HttpStatusCode.OK, Article);
        Serve(Third, HttpStatusCode.OK, Article);
        var pages = Pages();
        await ReadNowAsync(pages, Url, transient: false, ct);
        string?[] urls = [Second, Url, "ftp://news.example.test/x", Third, Second + "#top", null];

        var first = await pages.ReceiveAsync(urls, transient: false, ct);

        Assert.Equal(new (PageStatus?, string?)[] { (PageStatus.Pending, null), (PageStatus.Read, null), (null, "not http or https"), (PageStatus.Pending, null), (PageStatus.Pending, null), (null, "no URL") },
            first.Select(r => (r.Receipt?.Status, r.Rule)));
        Assert.Equal((first[0].Receipt, PageId.Of(Second), 3), (first[4].Receipt, first[4].Receipt!.PageId, await PageJobsAsync(ct)));
        var again = await pages.ReceiveAsync(urls, transient: false, ct);
        Assert.Equal(first, again);
        Assert.Equal(3, await PageJobsAsync(ct));

        while (await Worker(pages).RunOnceAsync(ct) > 0) { }
        var settled = await pages.ReceiveAsync(urls, transient: false, ct);
        Assert.Equal(new PageStatus?[] { PageStatus.Read, PageStatus.Read, null, PageStatus.Read, PageStatus.Read, null }, settled.Select(r => r.Receipt?.Status));
    }

    // A dead FETCH_PAGE job rerun (POST /api/batches/{id}/rerun): until the rerun stores its outcome the page reads FAILED with
    // the dead job's code (and a submit that day is answered with it, not queued); the rerun, under the same job, stores READ.
    [Fact]
    public async Task A_dead_page_job_rerun_leaves_the_page_failed_until_it_stores_its_outcome()
    {
        var ct = TestContext.Current.CancellationToken;
        var pages = Pages();
        var queued = await pages.StoredAsync((await pages.SubmitOneAsync(Url, transient: false, ct)).PageId, ct);
        await new JobDispatcher(_jobs, new BatchOptions(), _clock, Analyses()).RunOnceAsync(ct);

        Assert.Equal(1, await _jobs.RerunAsync(queued.BatchId!, _clock.GetUtcNow(), ct));
        var pending = (await pages.GetAsync(queued.Page.PageId, ct))!;
        Assert.Equal((PageStatus.Failed, "JOB_NOT_ON_THIS_HOST"), (pending.Status, pending.Problem));
        Assert.Equal(PageStatus.Failed, (await pages.SubmitOneAsync(Url, transient: false, ct)).Status);

        Assert.Equal(1, await Worker(pages).RunOnceAsync(ct));

        var stored = await pages.StoredAsync(queued.Page.PageId, ct);
        Assert.Equal((PageStatus.Read, (string?)null, queued.JobId, "王大明"), (stored.Page.Status, stored.Page.Problem, stored.JobId, Assert.Single(stored.Page.Persons!).Name));
        Assert.Equal(JobStatus.Succeeded, Assert.Single(await _jobs.ListItemsAsync(queued.BatchId!, ct)).Status);
    }

    [Fact]
    public async Task A_fetch_page_job_whose_payload_cannot_be_read_is_dead_lettered()
    {
        var ct = TestContext.Current.CancellationToken;
        await _jobs.EnqueueAsync("j1", JobTypes.FetchPage, "b1", "k1", "{\"pageId\":null}", T0, ct);
        await Worker(Pages()).RunOnceAsync(ct);
        var item = Assert.Single(await _jobs.ListItemsAsync(new("b1"), ct));
        Assert.Equal((JobStatus.DeadLetter, "INVALID_PAYLOAD"), (item.Status, item.ErrorCode));
    }

    // The page judgment (external-sources.md#page-judgment) is stored with the reading and read back; the persons are read
    // exactly as without it.
    [Fact]
    public async Task A_page_is_judged_and_the_judgment_stored_and_read_back_with_the_persons_unchanged()
    {
        var ct = TestContext.Current.CancellationToken;
        var judge = new PageJudge(new PageJudgeAnswer(PageCategory.Crime, true, [new PageParty("王大明", PagePartyKind.Person), new PageParty("林志強", PagePartyKind.Person)]));
        var pages = Judged(judge);
        var queued = (await pages.SubmittedPageAsync(Url, transient: false, ct));

        Assert.Equal(1, await Worker(pages).RunOnceAsync(ct));

        var page = (await pages.GetAsync(queued.PageId, ct))!;
        var judgment = page.Judgment!;
        Assert.Equal((PageJudgmentStatus.Judged, (PageCategory?)PageCategory.Crime, false, (PageTier?)PageTier.Key, "fake:0123456789ab"),
            (judgment.Status, judgment.Category, judgment.Organised, judgment.Tier, judgment.Version));
        Assert.Equal([new PageParty("王大明", PagePartyKind.Person)], judgment.Parties); // 林志強 is not written on the page
        Assert.Equal(["被告王大明（男，45歲）涉嫌詐欺，遭臺北地檢署提起公訴。"], judge.Sent);
        Assert.Equal([new BatchOptions().Timeout - PageReader.JudgmentMargin], judge.Limits); // the job's deadline less the margin
        Assert.Equal([(queued.PageId, 1, PageJudgmentStatus.Judged)], _judgments);
        Assert.Equal(JsonSerializer.Serialize(PageReadings.Read(queued.PageId, page.Text!, null, []), AmlJson.Options),
            JsonSerializer.Serialize(new PageReading(page.Persons!, page.OtherEvents!, page.Model), AmlJson.Options));
    }

    // A reading stored before the judgment existed (reading_json without the property) reads back with no judgment, and one
    // stored with it reads it back: no schema script.
    [Fact]
    public async Task A_stored_reading_without_a_judgment_reads_back_with_none()
    {
        var ct = TestContext.Current.CancellationToken;
        var pages = Judged(new PageJudge(new PageJudgeAnswer(PageCategory.Crime, false, [])));
        var queued = (await pages.SubmittedPageAsync(Url, transient: false, ct));
        await Worker(pages).RunOnceAsync(ct);
        Assert.Equal(PageJudgmentStatus.Judged, (await pages.GetAsync(queued.PageId, ct))!.Judgment!.Status);

        await using (var c = await _db.OpenAsync(ct))
        {
            var json = System.Text.Json.Nodes.JsonNode.Parse(await c.QuerySingleAsync<string>("SELECT reading_json FROM web_page WHERE page_id = @id", new { id = queued.PageId.ToString() }))!.AsObject();
            Assert.True(json.Remove("judgment"));
            await c.ExecuteAsync("UPDATE web_page SET reading_json = @json WHERE page_id = @id", new { json = json.ToJsonString(), id = queued.PageId.ToString() });
        }

        var page = (await pages.GetAsync(queued.PageId, ct))!;
        Assert.Equal((PageStatus.Read, (PageJudgment?)null, "王大明"), (page.Status, page.Judgment, Assert.Single(page.Persons!).Name));
    }

    // Submits the URL as given and reads it at once, as its FETCH_PAGE job would.
    private static async Task<PageId> ReadNowAsync(LocalPages pages, string url, bool transient, CancellationToken ct)
    {
        var queued = await pages.SubmittedPageAsync(url, transient, ct);
        await pages.FetchAsync(new PageJob(queued.PageId, url), (await pages.StoredAsync(queued.PageId, ct)).JobId!, lastAttempt: true, () => Task.CompletedTask, ct);
        return queued.PageId;
    }

    private async Task<int> PageJobsAsync(CancellationToken ct)
    {
        await using var c = await _db.OpenAsync(ct);
        return await c.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM job WHERE job_type = 'FETCH_PAGE'");
    }

    // A page the grounding search kept is transient (external-sources.md#where-the-page-lives): released, it is gone with its
    // fetch job, and the same URL submitted again that day is queued anew; a kept page released stays, and an unknown id is no error.
    [Theory]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public async Task A_released_transient_page_is_gone_with_its_job_and_a_kept_one_stays(bool transient, bool stays)
    {
        var ct = TestContext.Current.CancellationToken;
        var pages = Pages();
        var pageId = await ReadNowAsync(pages, Url, transient, ct);

        await pages.ReleaseAsync([pageId, PageId.Parse(new string('0', 64))], ct);

        Assert.Equal((stays, stays ? 1 : 0), ((await pages.GetAsync(pageId, ct)) is not null, await PageJobsAsync(ct)));
        Assert.Equal(stays ? PageStatus.Read : PageStatus.Pending, (await pages.SubmitOneAsync(Url, transient, ct)).Status);
    }

    // Kept wins: a kept submit of the page, before or after a transient one, keeps it; two transient submits leave it transient.
    [Theory]
    [InlineData(true, false, true)]
    [InlineData(false, true, true)]
    [InlineData(true, true, false)]
    public async Task A_kept_submit_before_or_after_a_transient_one_keeps_the_page(bool firstTransient, bool secondTransient, bool stays)
    {
        var ct = TestContext.Current.CancellationToken;
        var pages = Pages();
        var pageId = await ReadNowAsync(pages, Url, firstTransient, ct);
        await pages.SubmitOneAsync(Url, secondTransient, ct);

        await pages.ReleaseAsync([pageId], ct);

        Assert.Equal(stays, (await pages.GetAsync(pageId, ct)) is not null);
    }

    // A kept submit while the transient page's fetch is still queued (the day's job already holds the key) keeps it too.
    [Fact]
    public async Task A_kept_submit_while_the_transient_page_is_queued_keeps_it()
    {
        var ct = TestContext.Current.CancellationToken;
        var pages = Pages();
        var queued = await pages.SubmittedPageAsync(Url, transient: true, ct);
        Assert.Equal(PageStatus.Pending, (await pages.SubmitOneAsync(Url, transient: false, ct)).Status);
        await pages.FetchAsync(new PageJob(queued.PageId, Url), (await pages.StoredAsync(queued.PageId, ct)).JobId!, lastAttempt: true, () => Task.CompletedTask, ct);

        await pages.ReleaseAsync([queued.PageId], ct);

        Assert.Equal(PageStatus.Read, (await pages.GetAsync(queued.PageId, ct))!.Status);
    }

    // A transient page still PENDING is not released (its fetch job would find no page to store); the bound removes it later.
    [Fact]
    public async Task A_transient_page_still_pending_is_not_released()
    {
        var ct = TestContext.Current.CancellationToken;
        var pages = Pages();
        var queued = await pages.SubmittedPageAsync(Url, transient: true, ct);

        await pages.ReleaseAsync([queued.PageId], ct);

        Assert.Equal((PageStatus.Pending, 1), ((await pages.GetAsync(queued.PageId, ct))!.Status, await PageJobsAsync(ct)));
    }

    // A removed page's FETCH_PAGE jobs of every day go with it (their payload holds its URL), dead-lettered or not; another
    // page's job stays.
    [Fact]
    public async Task A_released_page_s_jobs_of_every_day_go_and_no_other_page_s_job()
    {
        var ct = TestContext.Current.CancellationToken;
        var pages = Pages();
        var pageId = await ReadNowAsync(pages, Url, transient: true, ct);
        var otherId = PageId.Of("https://news.example.test/a/2");
        await _jobs.EnqueueAsync("j-earlier", JobTypes.FetchPage, "b-earlier", $"{JobTypes.FetchPage}:{pageId}:2026-11-03", "{}", T0, ct);
        await _jobs.EnqueueAsync("j-other", JobTypes.FetchPage, "b-other", $"{JobTypes.FetchPage}:{otherId}:2026-11-04", "{}", T0, ct);
        await using (var c = await _db.OpenAsync(ct))
            await c.ExecuteAsync("UPDATE job SET status = 'DEAD_LETTER' WHERE job_id = 'j-earlier'");
        Assert.Equal(3, await PageJobsAsync(ct));

        await pages.ReleaseAsync([pageId], ct);

        await using var db = await _db.OpenAsync(ct);
        Assert.Equal(["j-other"], await db.QueryAsync<string>("SELECT job_id FROM job WHERE job_type = 'FETCH_PAGE'"));
    }

    // Both removals read only what they remove: the release by the primary key, the bound through the partial index over the
    // transient pages (0010), so a store with no transient page reads no page row for it. The worker's upkeep likewise reads
    // the PENDING pages alone (0011), from the index only (no page row), each job by its primary key.
    private static readonly string[] TwoIds = ["a", "b"];

    [Theory]
    [InlineData("Page.ReleasablePages", "SEARCH web_page USING INDEX sqlite_autoindex_web_page_1 (page_id=?)")]
    [InlineData("Page.ReleasePages", "SEARCH web_page USING INDEX sqlite_autoindex_web_page_1 (page_id=?)")]
    [InlineData("Page.ExpiredTransientPages", "SEARCH web_page USING INDEX ix_web_page_transient (requested_at<?)")]
    [InlineData("Page.StrandedPages", "SEARCH p USING COVERING INDEX ix_web_page_pending (requested_at<?)|CORRELATED SCALAR SUBQUERY 1|SEARCH j USING COVERING INDEX sqlite_autoindex_job_1 (job_id=?)")]
    public async Task Each_removal_and_the_upkeep_read_web_page_through_an_index(string statement, string plan)
    {
        var ct = TestContext.Current.CancellationToken;
        await using var c = await _db.OpenAsync(ct);

        var rows = await c.QueryAsync("EXPLAIN QUERY PLAN " + _db.Sql[statement], new { pageIds = TwoIds, before = "x" });

        Assert.Equal(plan, string.Join('|', rows.Select(r => (string)((IDictionary<string, object>)r)["detail"])));
    }

    /// <summary>Answers every piece alike, keeping each piece and the limit it was given; <paramref name="onCall"/> runs in each call.</summary>
    private sealed class PageJudge(PageJudgeAnswer? answer, Action<TimeSpan>? onCall = null) : IPageJudge
    {
        public List<string> Sent { get; } = [];
        public List<TimeSpan> Limits { get; } = [];

        public string Version => "fake:0123456789ab";

        public Task<PageJudgeAnswer?> JudgeAsync(string text, TimeSpan timeout, CancellationToken ct)
        {
            Sent.Add(text);
            Limits.Add(timeout);
            onCall?.Invoke(timeout);
            return Task.FromResult(answer);
        }
    }
}

using System.Net;
using System.Text;
using System.Text.Json;
using Aml.Core.PublicTextReading;
using Aml.Core.PublicTextReading.Pages;
using Aml.Core.PublicTextReading.Stages;
using Aml.Core.SharedKernel;
using Aml.Infra.PublicTextReading.Persistence;
using Aml.Infra.PublicTextReading.Web;
using Aml.Services.Cases;
using Aml.Services.Jobs;
using Aml.Services.Ports;
using Aml.Services.PublicTextReading;
using Dapper;

namespace Aml.Tests.Integration.Pages;

/// <summary>
/// Pages received by URL on SQLite (external-sources.md#received-url-source-2): the page record and its FETCH_PAGE job
/// queued together, the job run by the batch worker through the polite fetcher (pages from memory), transient problems
/// retried and the last attempt stored, a fresh page reused.
/// </summary>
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
    private readonly List<(string PageId, int Pieces, PageJudgmentStatus Status)> _judgments = [];

    private LocalPages Judged(IPageJudge judge) =>
        new(_pages, (url, ct) => WebPages.ReadAsync(_fetcher, url, ct), _clock, pageJudge: judge,
            observeJudgment: (pageId, pieces, judgment, _) => _judgments.Add((pageId, pieces, judgment.Status)));

    private CaseAnalysisJob Analyses() => new(_caseService, Aml.Infra.Cases.Txt.TxtCaseReader.ReadFiles);

    private BatchService Worker(LocalPages pages, int maxAttempts = 3) =>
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
        var bankInPlatformMode = new BatchService(_jobs, options, _clock, Analyses());
        Assert.Equal(1, await bankInPlatformMode.RunOnceAsync(ct));

        var platform = new BatchService(_jobs, options, _clock, Pages().Fetcher);
        var submitted = await platform.SubmitAsync([new BatchItemRequest("s-1", "e-1", CaseFiles())], ct);
        Assert.Equal(1, await platform.RunOnceAsync(ct));

        foreach (var batchId in new[] { (await pages.StoredAsync(queued.PageId, ct)).BatchId!, submitted.BatchId })
        {
            var batch = (await platform.GetAsync(batchId, ct))!;
            Assert.Equal((0, 0, 0, 1), (batch.Pending, batch.Running, batch.Succeeded, batch.DeadLetter));
            var item = Assert.Single(batch.Items);
            Assert.Equal((JobStatus.DeadLetter, "JOB_NOT_ON_THIS_HOST", 1, (string?)null), (item.Status, item.ErrorCode, item.AttemptCount, item.CaseId));
        }
        Assert.Empty(_stub.Requested);
        Assert.Empty(await _cases.SearchAsync("s-1", "e-1", null, 10, ct));
    }

    [Fact]
    public async Task A_received_url_is_queued_with_its_job_then_read_and_stored_with_its_persons()
    {
        var ct = TestContext.Current.CancellationToken;
        var pages = Pages();
        var receipt = await pages.SubmitOneAsync(Url, transient: false, ct);
        Assert.Equal(new PageReceipt(PageUrl.PageId(Url), Url, PageStatus.Pending, T0), receipt);
        var queued = (await pages.GetAsync(receipt.PageId, ct))!;

        // The payload names the page and its URL, nothing else.
        await using (var c = await _db.OpenAsync(ct))
            Assert.Equal($"{{\"pageId\":\"{queued.PageId}\",\"url\":\"{Url}\"}}", await c.QuerySingleAsync<string>("SELECT payload FROM job WHERE job_id = @id", new { id = (await pages.StoredAsync(queued.PageId, ct)).JobId }));

        Assert.Equal(1, await Worker(pages).RunOnceAsync(ct));
        var page = (await pages.GetAsync(queued.PageId, ct))!;
        Assert.Equal((PageStatus.Read, (string?)null, Url, "text/html", T0), (page.Status, page.Problem, page.FinalUrl, page.MediaType, page.FetchedAt));
        Assert.Equal("被告王大明（男，45歲）涉嫌詐欺，遭臺北地檢署提起公訴。", page.Text);
        var wang = Assert.Single(page.Persons!);
        Assert.Equal(($"WEB:{queued.PageId}-1", "王大明", 45, LegalStage.Indicted), (wang.ProfileKey, wang.Name, wang.StatedAge, wang.Stage));
        // Stored and read back whole.
        Assert.Equal(JsonSerializer.Serialize(PageReadings.Read(queued.PageId, page.Text!, null, []), CaseJson.Options),
            JsonSerializer.Serialize(new PageReading(page.Persons!, page.OtherEvents!, page.Model), CaseJson.Options));
        Assert.Null(page.Judgment); // no judge configured: not judged, which is not UNANSWERED

        var item = Assert.Single((await Worker(pages).GetAsync((await pages.StoredAsync(queued.PageId, ct)).BatchId!, ct))!.Items);
        Assert.Equal((JobStatus.Succeeded, (string?)null, (int?)null), (item.Status, item.CaseId, item.AnalysisRevision));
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

    [Fact]
    public async Task Two_submits_of_one_url_at_once_queue_one_job()
    {
        var ct = TestContext.Current.CancellationToken;
        var pages = Pages();

        var both = await Task.WhenAll(Task.Run(() => pages.SubmitOneAsync(Url, transient: false, ct), ct), Task.Run(() => pages.SubmitOneAsync(Url, transient: false, ct), ct));

        Assert.Equal([PageStatus.Pending, PageStatus.Pending], both.Select(s => s.Status));
        await using var c = await _db.OpenAsync(ct);
        Assert.Equal(1, await c.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM job WHERE job_type = 'FETCH_PAGE'"));
    }

    // A REFUSED or FAILED outcome is answered as stored within a day, not queued again; a day after its fetch it is queued again,
    // under a new job.
    [Theory]
    [InlineData(false, PageStatus.Failed, 86_399, false)]
    [InlineData(true, PageStatus.Refused, 86_399, false)]
    [InlineData(false, PageStatus.Failed, 86_400, true)]
    public async Task A_page_refused_or_failed_is_answered_as_stored_within_a_day_and_queued_again_after(bool refused, PageStatus outcome, int secondsLater, bool queued)
    {
        var ct = TestContext.Current.CancellationToken;
        if (refused) _web[Url] = (HttpStatusCode.Found, "location:http://169.254.169.254/latest/meta-data/", []);
        else Serve(Url, HttpStatusCode.ServiceUnavailable, "");
        var pages = Pages();
        await pages.SubmitOneAsync(Url, transient: false, ct);
        await Worker(pages, maxAttempts: 1).RunOnceAsync(ct);
        _clock.Advance(TimeSpan.FromSeconds(secondsLater));

        var again = await pages.SubmitOneAsync(Url, transient: false, ct);

        Assert.Equal((queued ? PageStatus.Pending : outcome, queued ? 2 : 1), (again.Status, await PageJobsAsync(ct)));
    }

    [Fact]
    public async Task A_fresh_page_is_reused_and_a_page_queued_today_is_not_queued_twice()
    {
        var ct = TestContext.Current.CancellationToken;
        var pages = Pages();
        var first = await pages.StoredAsync((await pages.SubmitOneAsync(Url, transient: false, ct)).PageId, ct);
        var again = await pages.StoredAsync((await pages.SubmitOneAsync(Url, transient: false, ct)).PageId, ct);
        Assert.Equal((first.JobId, PageStatus.Pending), (again.JobId, again.Page.Status));

        await Worker(pages).RunOnceAsync(ct);
        _clock.Advance(PageReceiver.MaxAge - TimeSpan.FromSeconds(1));
        var fresh = await pages.SubmitOneAsync(Url, transient: false, ct);
        Assert.Equal(PageStatus.Read, fresh.Status);
        Assert.Equal(1, await PageJobsAsync(ct));
    }

    // A kept page READ is answered as stored whatever its age, never fetched again by a submit (decisions.md, sources and list
    // types: the platform keeps what it read of a news URL so that the same URL is answered at once).
    [Theory]
    [InlineData(1)]
    [InlineData(30)]
    [InlineData(400)]
    public async Task A_kept_page_read_days_ago_is_answered_as_stored_and_not_fetched_again(int days)
    {
        var ct = TestContext.Current.CancellationToken;
        var pages = Pages();
        await pages.SubmitOneAsync(Url, transient: false, ct);
        await Worker(pages).RunOnceAsync(ct);
        _clock.Advance(TimeSpan.FromDays(days));

        var again = await pages.SubmitOneAsync(Url, transient: false, ct);

        Assert.Equal((new PageReceipt(PageUrl.PageId(Url), Url, PageStatus.Read, T0, FetchedAt: T0), 1), (again, await PageJobsAsync(ct)));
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
        var read = new PageReceipt(PageUrl.PageId(Url), Url, PageStatus.Read, T0, FetchedAt: T0);

        Assert.Equal(read, await pages.SubmitOneAsync(Url, transient: false, ct));
        _clock.Advance(TimeSpan.FromDays(30));

        Assert.Equal((read, 1), (await pages.SubmitOneAsync(Url, transient: false, ct), await PageJobsAsync(ct)));
    }

    // A transient page READ past the one-day bound is removed by the next submit and queued anew; its new fetch failing
    // (the job dead-lettered here) leaves nothing of the earlier one.
    [Fact]
    public async Task A_transient_page_read_past_the_bound_is_queued_anew_and_a_failed_fetch_keeps_nothing_of_it()
    {
        var ct = TestContext.Current.CancellationToken;
        var pages = Pages();
        var pageId = await ReadNowAsync(pages, Url, transient: true, ct);
        _clock.Advance(PageReceiver.MaxAge);

        var receipt = await pages.SubmitOneAsync(Url, transient: true, ct);
        var requeued = await pages.StoredAsync(pageId, ct);
        await new BatchService(_jobs, new BatchOptions(), _clock, Analyses()).RunOnceAsync(ct);

        Assert.Equal((new PageReceipt(pageId, Url, PageStatus.Pending, _clock.GetUtcNow()), 1), (receipt, await PageJobsAsync(ct)));
        Assert.Equal(new PageUnderJob(new PageRecord(pageId, Url, PageStatus.Failed, _clock.GetUtcNow(), "JOB_NOT_ON_THIS_HOST", FetchedAt: _clock.GetUtcNow()),
            requeued.JobId, requeued.BatchId), await pages.StoredAsync(pageId, ct));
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
        Assert.Equal((first[0].Receipt, PageUrl.PageId(Second), 3), (first[4].Receipt, first[4].Receipt!.PageId, await PageJobsAsync(ct)));
        var again = await pages.ReceiveAsync(urls, transient: false, ct);
        Assert.Equal(first, again);
        Assert.Equal(3, await PageJobsAsync(ct));

        while (await Worker(pages).RunOnceAsync(ct) > 0) { }
        var settled = await pages.ReceiveAsync(urls, transient: false, ct);
        Assert.Equal(new PageStatus?[] { PageStatus.Read, PageStatus.Read, null, PageStatus.Read, PageStatus.Read, null }, settled.Select(r => r.Receipt?.Status));
    }

    /// <summary>The store, counting its calls: each a transaction (or one read).</summary>
    private sealed class CountingStore(IPageStore inner) : IPageStore
    {
        public List<string> Calls { get; } = [];

        public Task<PageUnderJob?> GetAsync(string pageId, CancellationToken ct) { Calls.Add(nameof(GetAsync)); return inner.GetAsync(pageId, ct); }
        public Task<IReadOnlyList<PageUnderJob>> GetAllAsync(IReadOnlyList<string> pageIds, CancellationToken ct) { Calls.Add(nameof(GetAllAsync)); return inner.GetAllAsync(pageIds, ct); }
        public Task<IReadOnlyList<PageReceipt>> GetReceiptsAsync(IReadOnlyList<string> pageIds, CancellationToken ct) { Calls.Add(nameof(GetReceiptsAsync)); return inner.GetReceiptsAsync(pageIds, ct); }
        public Task<IReadOnlyList<StoredPage>> SubmittedAsync(IReadOnlyList<string> pageIds, bool transient, DateTimeOffset before, CancellationToken ct)
        {
            Calls.Add(nameof(SubmittedAsync));
            return inner.SubmittedAsync(pageIds, transient, before, ct);
        }
        public Task<IReadOnlyList<PageReceipt>> QueueAsync(IReadOnlyList<(PageReceipt Page, NewJob Job)> pages, bool transient, CancellationToken ct)
        {
            Calls.Add(nameof(QueueAsync));
            return inner.QueueAsync(pages, transient, ct);
        }
        public Task<bool> SaveAsync(PageUnderJob stored, CancellationToken ct) { Calls.Add(nameof(SaveAsync)); return inner.SaveAsync(stored, ct); }
        public Task<int> QueueStrandedAsync(DateTimeOffset before, Func<PageReceipt, NewJob> job, CancellationToken ct) { Calls.Add(nameof(QueueStrandedAsync)); return inner.QueueStrandedAsync(before, job, ct); }
        public Task ReleaseAsync(IReadOnlyList<string> pageIds, DateTimeOffset before, CancellationToken ct) { Calls.Add(nameof(ReleaseAsync)); return inner.ReleaseAsync(pageIds, before, ct); }
    }

    // The store cost of one request of 500 stored kept pages READ: one store call, SubmittedAsync (the one-day bound's read
    // through the partial index, then one write of the keep and the receipts' read: PageStore.SubmittedAsync); no queueing.
    [Fact]
    public async Task One_request_of_500_stored_kept_pages_costs_one_store_call()
    {
        var ct = TestContext.Current.CancellationToken;
        string[] urls = [.. Enumerable.Range(1, 500).Select(i => $"https://news.example.test/many/{i}")];
        Assert.Equal(500, (await Pages().SubmitAsync(urls, transient: false, ct)).Count(p => p.Status == PageStatus.Pending));
        await using (var c = await _db.OpenAsync(ct))
            await c.ExecuteAsync("UPDATE web_page SET status = 'READ', fetched_at = requested_at, main_text = 'x', content_hash = 'h', published_on_source = 'MISSING'");
        _clock.Advance(TimeSpan.FromDays(30));
        var store = new CountingStore(_pages);
        var pages = new LocalPages(store, (_, _) => throw new NotSupportedException(), _clock);

        var answered = await pages.SubmitAsync(urls, transient: false, ct);

        Assert.Equal(["SubmittedAsync"], store.Calls);
        Assert.Equal((500, 500), (answered.Count(p => p.Status == PageStatus.Read), await PageJobsAsync(ct)));
    }

    [Fact]
    public async Task A_transient_problem_is_retried_and_the_last_attempt_stores_the_page_failed()
    {
        var ct = TestContext.Current.CancellationToken;
        Serve(Url, HttpStatusCode.ServiceUnavailable, "");
        var pages = Pages();
        var queued = (await pages.SubmittedPageAsync(Url, transient: false, ct));
        var worker = Worker(pages, maxAttempts: 2);

        await worker.RunOnceAsync(ct);
        var item = Assert.Single((await worker.GetAsync((await pages.StoredAsync(queued.PageId, ct)).BatchId!, ct))!.Items);
        Assert.Equal((JobStatus.Pending, 1, "HTTP_STATUS:503"), (item.Status, item.AttemptCount, item.ErrorCode));
        Assert.Equal(PageStatus.Pending, (await pages.GetAsync(queued.PageId, ct))!.Status);

        await worker.RunOnceAsync(ct);
        var page = (await pages.GetAsync(queued.PageId, ct))!;
        Assert.Equal((PageStatus.Failed, "HTTP_STATUS:503", (IReadOnlyList<PagePerson>?)null), (page.Status, page.Problem, page.Persons));
        Assert.Equal(JobStatus.Succeeded, Assert.Single((await worker.GetAsync((await pages.StoredAsync(queued.PageId, ct)).BatchId!, ct))!.Items).Status);
    }

    [Fact]
    public async Task A_permanent_problem_refuses_the_page_at_once()
    {
        var ct = TestContext.Current.CancellationToken;
        var pages = Pages();
        var queued = await pages.SubmittedPageAsync("https://news.example.test/redirect", transient: false, ct);
        _web["https://news.example.test/redirect"] = (HttpStatusCode.Found, "location:http://169.254.169.254/latest/meta-data/", []);

        await Worker(pages).RunOnceAsync(ct);
        var page = (await pages.GetAsync(queued.PageId, ct))!;
        Assert.Equal((PageStatus.Refused, "URL_NOT_ALLOWED", (string?)null), (page.Status, page.Problem, page.Text));
        Assert.DoesNotContain(_stub.RequestedUrls, u => u.Host == "169.254.169.254");
        var item = Assert.Single((await Worker(pages).GetAsync((await pages.StoredAsync(queued.PageId, ct)).BatchId!, ct))!.Items);
        Assert.Equal((JobStatus.Succeeded, 1), (item.Status, item.AttemptCount));
    }

    [Fact]
    public async Task A_missing_stage_answer_is_retried_and_the_last_attempt_stores_the_reading_with_the_indicator()
    {
        var ct = TestContext.Current.CancellationToken;
        var pages = Pages(new Answer("classifier", LegalStage.Indicted), new Answer("llm", null));
        var queued = (await pages.SubmittedPageAsync(Url, transient: false, ct));
        var worker = Worker(pages, maxAttempts: 2);

        await worker.RunOnceAsync(ct);
        Assert.Equal("STAGE_NO_ANSWER", Assert.Single((await worker.GetAsync((await pages.StoredAsync(queued.PageId, ct)).BatchId!, ct))!.Items).ErrorCode);
        Assert.Equal(PageStatus.Pending, (await pages.GetAsync(queued.PageId, ct))!.Status);

        await worker.RunOnceAsync(ct);
        var wang = Assert.Single((await pages.GetAsync(queued.PageId, ct))!.Persons!);
        Assert.Equal((LegalStage.Unknown, "STAGE_READER_NO_ANSWER"), (wang.Stage, Assert.Single(wang.StageReasonCodes)));
    }

    [Fact]
    public async Task An_outcome_of_a_job_the_page_is_no_longer_queued_under_or_over_the_job_s_stored_result_is_not_stored()
    {
        var ct = TestContext.Current.CancellationToken;
        var pages = Pages();
        var queued = await pages.StoredAsync((await pages.SubmitOneAsync(Url, transient: false, ct)).PageId, ct);
        Assert.False(await _pages.SaveAsync(queued with { JobId = "another", Page = queued.Page with { Status = PageStatus.Refused, Problem = "ROBOTS_DISALLOWED" } }, ct));
        Assert.True(await _pages.SaveAsync(queued with { Page = queued.Page with { Status = PageStatus.Refused, Problem = "ROBOTS_DISALLOWED", FetchedAt = T0 } }, ct));
        Assert.False(await _pages.SaveAsync(queued with { Page = queued.Page with { Status = PageStatus.Failed, Problem = "HTTP_STATUS:503", FetchedAt = T0 } }, ct));
        var page = (await _pages.GetAsync(queued.Page.PageId, ct))!.Page;
        Assert.Equal((PageStatus.Refused, "ROBOTS_DISALLOWED"), (page.Status, page.Problem));
    }

    /// <summary>A job dead-lettered on its last attempt (timeout, exception) stores its page FAILED with the job's error code, never PENDING.</summary>
    [Theory]
    [InlineData(true, "TIMEOUT")]
    [InlineData(false, "EXCEPTION:InvalidOperationException")]
    public async Task A_page_whose_job_dies_on_its_last_attempt_is_stored_failed_with_the_job_error(bool timesOut, string code)
    {
        var ct = TestContext.Current.CancellationToken;
        var options = new BatchOptions { MaxAttempts = 1, RetryDelay = TimeSpan.Zero };
        var pages = new LocalPages(_pages, (_, token) =>
        {
            if (!timesOut) throw new InvalidOperationException("reader broke");
            _clock.Advance(options.Timeout);
            token.ThrowIfCancellationRequested();
            return Task.FromResult(new PageFetch(null, null, null, null, null));
        }, _clock);
        var queued = await pages.StoredAsync((await pages.SubmitOneAsync(Url, transient: false, ct)).PageId, ct);

        await new BatchService(_jobs, options, _clock, Analyses(), pages.Fetcher).RunOnceAsync(ct);
        var item = Assert.Single(await _jobs.ListItemsAsync(queued.BatchId!, ct));
        Assert.Equal((JobStatus.DeadLetter, code), (item.Status, item.ErrorCode));
        var stored = await pages.StoredAsync(queued.Page.PageId, ct);
        Assert.Equal((PageStatus.Failed, code, queued.JobId, _clock.GetUtcNow()), (stored.Page.Status, stored.Page.Problem, stored.JobId, stored.Page.FetchedAt));
    }

    /// <summary>
    /// A job the store dead-letters (its lease reclaimed on its last attempt, a release past the limit) or one this host does
    /// not run leaves no page PENDING either: the page is FAILED with the job's error code, and the same URL submitted again
    /// that day is answered as stored, not as queued under the dead job.
    /// </summary>
    [Theory]
    [InlineData("LEASE_EXPIRED")]
    [InlineData("RELEASE_LIMIT")]
    [InlineData("JOB_NOT_ON_THIS_HOST")]
    public async Task A_page_whose_job_the_store_dead_letters_is_failed_with_the_job_error_not_left_pending(string code)
    {
        var ct = TestContext.Current.CancellationToken;
        var options = new BatchOptions { MaxAttempts = 1, MaxReleases = 0, RetryDelay = TimeSpan.Zero };
        using var stopping = CancellationTokenSource.CreateLinkedTokenSource(ct);
        var pages = new LocalPages(_pages, (_, token) =>
        {
            stopping.Cancel(); // the host stops while the page is fetched
            token.ThrowIfCancellationRequested();
            return Task.FromResult(new PageFetch(null, null, null, null, null));
        }, _clock);
        var queued = await pages.StoredAsync((await pages.SubmitOneAsync(Url, transient: false, ct)).PageId, ct);
        switch (code)
        {
            case "LEASE_EXPIRED":
                Assert.Single(await _jobs.ClaimAsync("dead-worker", 1, T0, T0.AddMinutes(1), ct)); // attempt 1 of 1, its worker gone
                _clock.Advance(TimeSpan.FromMinutes(2));
                Assert.Equal(0, await new BatchService(_jobs, options, _clock, Analyses(), pages.Fetcher).RunOnceAsync(ct));
                break;
            case "RELEASE_LIMIT":
                var worker = new BatchService(_jobs, options, _clock, Analyses(), pages.Fetcher);
                Assert.Equal(1, await worker.RunOnceAsync(stopping.Token));
                await worker.DrainAsync(ct);
                break;
            default:
                Assert.Equal(1, await new BatchService(_jobs, options, _clock, Analyses()).RunOnceAsync(ct));
                break;
        }

        var item = Assert.Single(await _jobs.ListItemsAsync(queued.BatchId!, ct));
        Assert.Equal((JobStatus.DeadLetter, code), (item.Status, item.ErrorCode));
        var stored = await pages.StoredAsync(queued.Page.PageId, ct);
        Assert.Equal((PageStatus.Failed, code, queued.JobId, _clock.GetUtcNow()), (stored.Page.Status, stored.Page.Problem, stored.JobId, stored.Page.FetchedAt));
        var again = await pages.SubmitOneAsync(Url, transient: false, ct);
        Assert.Equal((PageStatus.Failed, 1), (again.Status, await PageJobsAsync(ct)));
    }

    // A dead FETCH_PAGE job rerun (POST /api/batches/{id}/rerun): until the rerun stores its outcome the page reads FAILED with
    // the dead job's code (and a submit that day is answered with it, not queued); the rerun, under the same job, stores READ.
    [Fact]
    public async Task A_dead_page_job_rerun_leaves_the_page_failed_until_it_stores_its_outcome()
    {
        var ct = TestContext.Current.CancellationToken;
        var pages = Pages();
        var queued = await pages.StoredAsync((await pages.SubmitOneAsync(Url, transient: false, ct)).PageId, ct);
        await new BatchService(_jobs, new BatchOptions(), _clock, Analyses()).RunOnceAsync(ct);

        Assert.Equal(1, await _jobs.RerunAsync(queued.BatchId!, _clock.GetUtcNow(), ct));
        var pending = (await pages.GetAsync(queued.Page.PageId, ct))!;
        Assert.Equal((PageStatus.Failed, "JOB_NOT_ON_THIS_HOST"), (pending.Status, pending.Problem));
        Assert.Equal(PageStatus.Failed, (await pages.SubmitOneAsync(Url, transient: false, ct)).Status);

        Assert.Equal(1, await Worker(pages).RunOnceAsync(ct));

        var stored = await pages.StoredAsync(queued.Page.PageId, ct);
        Assert.Equal((PageStatus.Read, (string?)null, queued.JobId, "王大明"), (stored.Page.Status, stored.Page.Problem, stored.JobId, Assert.Single(stored.Page.Persons!).Name));
        Assert.Equal(JobStatus.Succeeded, Assert.Single(await _jobs.ListItemsAsync(queued.BatchId!, ct)).Status);
    }

    // A page FAILED before, queued again a day later, whose new job dies: FAILED with the job's error and nothing of the earlier
    // fetch (the bank refuses a FAILED page from the platform that carries a text, a reading or a date).
    [Fact]
    public async Task A_failed_page_queued_again_whose_job_dies_keeps_nothing_of_the_earlier_fetch()
    {
        var ct = TestContext.Current.CancellationToken;
        Serve(Url, HttpStatusCode.ServiceUnavailable, "<html><head><title>稍後再試</title></head></html>");
        var pages = Pages();
        var first = (await pages.SubmittedPageAsync(Url, transient: false, ct));
        await Worker(pages, maxAttempts: 1).RunOnceAsync(ct);
        Assert.Equal(PageStatus.Failed, (await pages.GetAsync(first.PageId, ct))!.Status);

        _clock.Advance(PageReceiver.MaxAge);
        var requeued = await pages.StoredAsync((await pages.SubmitOneAsync(Url, transient: false, ct)).PageId, ct);
        await new BatchService(_jobs, new BatchOptions(), _clock, Analyses()).RunOnceAsync(ct);

        Assert.Equal(new PageUnderJob(new PageRecord(first.PageId, Url, PageStatus.Failed, _clock.GetUtcNow(), "JOB_NOT_ON_THIS_HOST", FetchedAt: _clock.GetUtcNow()),
            requeued.JobId, requeued.BatchId), await pages.StoredAsync(first.PageId, ct));
    }

    // A crash after the page is stored and before its job is completed: the job's lease expires, it runs again, and stores
    // the same page under the same job, once.
    [Fact]
    public async Task A_job_replayed_after_its_page_was_stored_stores_one_page_with_the_same_result()
    {
        var ct = TestContext.Current.CancellationToken;
        var pages = Pages();
        var queued = (await pages.SubmittedPageAsync(Url, transient: false, ct));
        var claimed = Assert.Single(await _jobs.ClaimAsync("crashed-worker", 1, T0, T0.AddMinutes(5), ct));
        await pages.FetchAsync(new PageJob(queued.PageId, Url), claimed.JobId, lastAttempt: false, () => Task.CompletedTask, ct);
        var stored = await pages.StoredAsync(queued.PageId, ct);
        Assert.Equal((PageStatus.Read, claimed.JobId), (stored.Page.Status, stored.JobId));

        _clock.Advance(TimeSpan.FromMinutes(6)); // the lease has expired; its retry delay is zero
        Assert.Equal(1, await Worker(pages).RunOnceAsync(ct)); // reclaimed and, its retry delay zero, run again

        var replayed = await pages.StoredAsync(queued.PageId, ct);
        Assert.Equal(claimed.JobId, replayed.JobId);
        Assert.Equal(JsonSerializer.Serialize(stored.Page with { FetchedAt = null }, CaseJson.Options), JsonSerializer.Serialize(replayed.Page with { FetchedAt = null }, CaseJson.Options));
        var item = Assert.Single(await _jobs.ListItemsAsync((await pages.StoredAsync(queued.PageId, ct)).BatchId!, ct));
        Assert.Equal((JobStatus.Succeeded, 2), (item.Status, item.AttemptCount));
        await using var c = await _db.OpenAsync(ct);
        Assert.Equal((1, 1), (await c.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM web_page"), await c.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM job WHERE job_type = 'FETCH_PAGE'")));
    }

    // The first completion write fails (pipeline-api-and-batch.md#controls, checkpoint): a page the job already stored READ or
    // REFUSED is its result, so the retry fetches nothing, judges nothing and succeeds whatever the site answers now; a page
    // still PENDING after a retryable failure is fetched again.
    [Theory]
    [InlineData(HttpStatusCode.OK, HttpStatusCode.ServiceUnavailable, PageStatus.Read, 1, 1, 2)]
    [InlineData(HttpStatusCode.Found, HttpStatusCode.OK, PageStatus.Refused, 1, 0, 2)]
    [InlineData(HttpStatusCode.ServiceUnavailable, HttpStatusCode.OK, PageStatus.Read, 2, 1, 3)]
    public async Task A_retry_after_a_failed_completion_write_keeps_the_page_the_job_stored(HttpStatusCode first, HttpStatusCode second,
        PageStatus status, int fetches, int judged, int attempts)
    {
        var ct = TestContext.Current.CancellationToken;
        void Answer(HttpStatusCode code)
        {
            if (code == HttpStatusCode.Found) _web[Url] = (code, "location:http://169.254.169.254/latest/meta-data/", []);
            else Serve(Url, code, code == HttpStatusCode.OK ? Article : "");
        }
        var judge = new PageJudge(new PageJudgeAnswer(PageCategory.Crime, false, []));
        var pages = Judged(judge);
        var queued = await pages.StoredAsync((await pages.SubmitOneAsync(Url, transient: false, ct)).PageId, ct);
        var worker = new BatchService(new ScriptedQueue(_jobs, completeFailures: 1), new BatchOptions { RetryDelay = TimeSpan.Zero }, _clock, Analyses(), pages.Fetcher);
        Answer(first);
        Assert.Equal(1, await worker.RunOnceAsync(ct));
        Answer(second);

        while (await worker.RunOnceAsync(ct) > 0) { }

        var item = Assert.Single(await _jobs.ListItemsAsync(queued.BatchId!, ct));
        Assert.Equal((status, queued.JobId, fetches, judged, JobStatus.Succeeded, attempts),
            ((await pages.GetAsync(queued.Page.PageId, ct))!.Status, (await pages.StoredAsync(queued.Page.PageId, ct)).JobId,
            _stub.RequestedUrls.Count(u => u.AbsoluteUri == Url), judge.Sent.Count, item.Status, item.AttemptCount));
    }

    [Fact]
    public async Task A_fetch_page_job_whose_payload_cannot_be_read_is_dead_lettered()
    {
        var ct = TestContext.Current.CancellationToken;
        await _jobs.EnqueueAsync("j1", JobTypes.FetchPage, "b1", "k1", "{\"pageId\":null}", T0, ct);
        await Worker(Pages()).RunOnceAsync(ct);
        var item = Assert.Single(await _jobs.ListItemsAsync("b1", ct));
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
        Assert.Equal(JsonSerializer.Serialize(PageReadings.Read(queued.PageId, page.Text!, null, []), CaseJson.Options),
            JsonSerializer.Serialize(new PageReading(page.Persons!, page.OtherEvents!, page.Model), CaseJson.Options));
    }

    [Fact]
    public async Task A_missing_judgment_answer_is_retried_and_the_last_attempt_stores_it_unanswered()
    {
        var ct = TestContext.Current.CancellationToken;
        var judge = new PageJudge(null);
        var pages = Judged(judge);
        var queued = (await pages.SubmittedPageAsync(Url, transient: false, ct));
        var worker = Worker(pages, maxAttempts: 2);

        await worker.RunOnceAsync(ct);
        Assert.Equal("STAGE_NO_ANSWER", Assert.Single((await worker.GetAsync((await pages.StoredAsync(queued.PageId, ct)).BatchId!, ct))!.Items).ErrorCode);
        Assert.Equal(PageStatus.Pending, (await pages.GetAsync(queued.PageId, ct))!.Status);

        await worker.RunOnceAsync(ct);
        var page = (await pages.GetAsync(queued.PageId, ct))!;
        Assert.Equal((PageStatus.Read, PageJudgmentStatus.Unanswered, (PageCategory?)null, (PageTier?)null, 0),
            (page.Status, page.Judgment!.Status, page.Judgment.Category, page.Judgment.Tier, page.Judgment.Parties.Count));
        Assert.Equal("王大明", Assert.Single(page.Persons!).Name);
        Assert.Equal(2, judge.Sent.Count);
        // Each attempt's judgment told once: the page, the pieces asked and the outcome.
        Assert.Equal([(queued.PageId, 1, PageJudgmentStatus.Unanswered), (queued.PageId, 1, PageJudgmentStatus.Unanswered)], _judgments);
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
            var json = System.Text.Json.Nodes.JsonNode.Parse(await c.QuerySingleAsync<string>("SELECT reading_json FROM web_page WHERE page_id = @id", new { id = queued.PageId }))!.AsObject();
            Assert.True(json.Remove("judgment"));
            await c.ExecuteAsync("UPDATE web_page SET reading_json = @json WHERE page_id = @id", new { json = json.ToJsonString(), id = queued.PageId });
        }

        var page = (await pages.GetAsync(queued.PageId, ct))!;
        Assert.Equal((PageStatus.Read, (PageJudgment?)null, "王大明"), (page.Status, page.Judgment, Assert.Single(page.Persons!).Name));
    }

    private const string LongArticle = "被告王大明涉嫌詐欺，遭臺北地檢署提起公訴。";

    // Each call is given the time to the job's deadline less the 5 s margin; under MinCall (2 s) of that no call is made and
    // the page is UNANSWERED, stored so on the last attempt.
    [Theory]
    [InlineData(6, new int[0], PageJudgmentStatus.Unanswered)]
    [InlineData(20, new[] { 15 }, PageJudgmentStatus.Judged)]
    public async Task A_call_is_given_the_time_to_the_deadline_less_the_margin_and_none_is_made_under_the_minimum(int secondsLeft, int[] limits, PageJudgmentStatus status)
    {
        var ct = TestContext.Current.CancellationToken;
        var judge = new PageJudge(new PageJudgeAnswer(PageCategory.Crime, false, []));
        var pages = Judged(judge);
        var queued = (await pages.SubmittedPageAsync(Url, transient: false, ct));

        await pages.FetchAsync(new PageJob(queued.PageId, Url), (await pages.StoredAsync(queued.PageId, ct)).JobId!, lastAttempt: true, () => Task.CompletedTask, ct,
            deadline: _clock.GetUtcNow() + TimeSpan.FromSeconds(secondsLeft));

        Assert.Equal(limits.Select(s => TimeSpan.FromSeconds(s)), judge.Limits);
        var page = (await pages.GetAsync(queued.PageId, ct))!;
        Assert.Equal((PageStatus.Read, status, "王大明"), (page.Status, page.Judgment!.Status, Assert.Single(page.Persons!).Name));
    }

    // A page of 9,001 characters or more goes in pieces; with too little left after the first, no further piece is asked.
    [Fact]
    public async Task A_deadline_reached_between_pieces_leaves_the_page_unanswered_and_no_further_call_is_made()
    {
        var ct = TestContext.Current.CancellationToken;
        Serve(Url, HttpStatusCode.OK, $"<html><body><article><p>{LongArticle}{new string('甲', 9000)}</p></article></body></html>");
        var judge = new PageJudge(new PageJudgeAnswer(PageCategory.Crime, false, []), onCall: _ => _clock.Advance(TimeSpan.FromSeconds(10)));
        var pages = Judged(judge);
        var queued = (await pages.SubmittedPageAsync(Url, transient: false, ct));

        await pages.FetchAsync(new PageJob(queued.PageId, Url), (await pages.StoredAsync(queued.PageId, ct)).JobId!, lastAttempt: true, () => Task.CompletedTask, ct, deadline: _clock.GetUtcNow() + TimeSpan.FromSeconds(16));

        // The first piece got 16 − 5 = 11 s; the second would get 6 − 5 = 1 s, under the minimum, and is not asked.
        Assert.Equal([TimeSpan.FromSeconds(11)], judge.Limits);
        var page = (await pages.GetAsync(queued.PageId, ct))!;
        Assert.Equal((PageStatus.Read, PageJudgmentStatus.Unanswered), (page.Status, page.Judgment!.Status));
        Assert.Equal([(queued.PageId, 1, PageJudgmentStatus.Unanswered)], _judgments);
    }

    // A slow judge on the last attempt, run by the worker: the call is cut off at the time it was given, before the job's
    // deadline, so the page is stored READ with its persons and an UNANSWERED judgment and the job succeeds, never TIMEOUT.
    [Fact]
    public async Task A_slow_judge_on_the_last_attempt_leaves_the_page_read_and_unanswered_not_the_job_timed_out()
    {
        var ct = TestContext.Current.CancellationToken;
        var judge = new PageJudge(null, onCall: limit => _clock.Advance(limit));
        var pages = Judged(judge);
        var queued = (await pages.SubmittedPageAsync(Url, transient: false, ct));

        await Worker(pages, maxAttempts: 1).RunOnceAsync(ct);

        var item = Assert.Single((await Worker(pages).GetAsync((await pages.StoredAsync(queued.PageId, ct)).BatchId!, ct))!.Items);
        Assert.Equal((JobStatus.Succeeded, (string?)null), (item.Status, item.ErrorCode));
        var page = (await pages.GetAsync(queued.PageId, ct))!;
        Assert.Equal((PageStatus.Read, PageJudgmentStatus.Unanswered, "王大明"), (page.Status, page.Judgment!.Status, Assert.Single(page.Persons!).Name));
    }

    [Fact]
    public async Task A_cancelled_job_stops_the_judgment_calls_and_stores_nothing()
    {
        var ct = TestContext.Current.CancellationToken;
        Serve(Url, HttpStatusCode.OK, $"<html><body><article><p>{LongArticle}{new string('甲', 9000)}</p></article></body></html>");
        using var job = CancellationTokenSource.CreateLinkedTokenSource(ct);
        var judge = new PageJudge(new PageJudgeAnswer(PageCategory.Crime, false, []), onCall: _ => job.Cancel());
        var pages = Judged(judge);
        var queued = await pages.StoredAsync((await pages.SubmitOneAsync(Url, transient: false, ct)).PageId, ct);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            pages.FetchAsync(new PageJob(queued.Page.PageId, Url), queued.JobId!, lastAttempt: true, () => Task.CompletedTask, job.Token));

        Assert.Single(judge.Sent);
        Assert.Equal(PageStatus.Pending, (await pages.GetAsync(queued.Page.PageId, ct))!.Status);
        Assert.Empty(_judgments);
    }

    // Submits the URL as given and reads it at once, as its FETCH_PAGE job would.
    private static async Task<string> ReadNowAsync(LocalPages pages, string url, bool transient, CancellationToken ct)
    {
        var queued = await pages.SubmittedPageAsync(url, transient, ct);
        await pages.FetchAsync(new PageJob(queued.PageId, url), (await pages.StoredAsync(queued.PageId, ct)).JobId!, lastAttempt: true, () => Task.CompletedTask, ct);
        return queued.PageId;
    }

    // The store reads any number of ids, 500 an IN list (PageStore.IdsPerStatement): 1,200 ids, 1,000 of them stored, their
    // pages and their receipts read whole.
    [Fact]
    public async Task The_store_reads_any_number_of_ids_in_lists_of_500()
    {
        var ct = TestContext.Current.CancellationToken;
        string[] urls = [.. Enumerable.Range(1, 1000).Select(i => $"https://news.example.test/many/{i}")];
        await Pages().SubmitAsync(urls, transient: false, ct);
        string[] ids = [.. urls.Select(PageUrl.PageId), .. Enumerable.Range(1, 200).Select(i => i.ToString("x64", System.Globalization.CultureInfo.InvariantCulture))];

        var found = await _pages.GetAllAsync(ids, ct);
        var receipts = await _pages.GetReceiptsAsync(ids, ct);

        Assert.Equal(urls.Select(PageUrl.PageId).Order(StringComparer.Ordinal), found.Select(p => p.Page.PageId).Order(StringComparer.Ordinal));
        Assert.Equal(urls.Select(PageUrl.PageId).Order(StringComparer.Ordinal), receipts.Select(p => p.PageId).Order(StringComparer.Ordinal));
    }

    private async Task<int> PageJobsAsync(CancellationToken ct)
    {
        await using var c = await _db.OpenAsync(ct);
        return await c.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM job WHERE job_type = 'FETCH_PAGE'");
    }

    // A page the grounding search kept is transient (external-sources.md#where-the-page-lives): released, it is gone with its
    // fetch job, and the same URL submitted again that day is queued anew; a kept page released stays, as an unknown id is no error.
    [Theory]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public async Task A_released_transient_page_is_gone_with_its_job_and_a_kept_one_stays(bool transient, bool stays)
    {
        var ct = TestContext.Current.CancellationToken;
        var pages = Pages();
        var pageId = await ReadNowAsync(pages, Url, transient, ct);

        await pages.ReleaseAsync([pageId, new string('0', 64), "not-a-page-id"], ct);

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

    // The one-day bound, run by the next submit of any page: a transient page requested a day ago or more is gone, one just
    // under a day still there, a kept page of any age still there.
    [Theory]
    [InlineData(true, 86_400, false)]
    [InlineData(true, 86_399, true)]
    [InlineData(false, 864_000, true)]
    public async Task A_transient_page_a_day_old_is_removed_by_the_next_submit(bool transient, int secondsLater, bool stays)
    {
        var ct = TestContext.Current.CancellationToken;
        Serve("https://news.example.test/a/2", HttpStatusCode.OK, Article);
        var pages = Pages();
        var pageId = await ReadNowAsync(pages, Url, transient, ct);
        _clock.Advance(TimeSpan.FromSeconds(secondsLater));

        await pages.SubmitOneAsync("https://news.example.test/a/2", transient: false, ct);

        Assert.Equal(stays, (await pages.GetAsync(pageId, ct)) is not null);
    }

    // The bound runs with a release too, not only with a submit: a transient page a day old is gone after a release naming
    // another page.
    [Fact]
    public async Task The_one_day_bound_runs_with_a_release()
    {
        var ct = TestContext.Current.CancellationToken;
        var pages = Pages();
        var pageId = await ReadNowAsync(pages, Url, transient: true, ct);
        _clock.Advance(PageReceiver.MaxAge);

        await pages.ReleaseAsync([new string('0', 64)], ct);

        Assert.Equal((false, 0), ((await pages.GetAsync(pageId, ct)) is not null, await PageJobsAsync(ct)));
    }

    // A transient page still PENDING a day or more after it was requested stays: its fetch must end first.
    [Fact]
    public async Task A_pending_transient_page_older_than_a_day_stays()
    {
        var ct = TestContext.Current.CancellationToken;
        Serve("https://news.example.test/a/2", HttpStatusCode.OK, Article);
        var pages = Pages();
        var queued = await pages.SubmittedPageAsync(Url, transient: true, ct);
        _clock.Advance(TimeSpan.FromDays(2));

        await pages.SubmitOneAsync("https://news.example.test/a/2", transient: false, ct);
        await pages.ReleaseAsync([queued.PageId], ct);

        Assert.Equal(PageStatus.Pending, (await pages.GetAsync(queued.PageId, ct))!.Status);
    }

    // A removed page's FETCH_PAGE jobs of every day go with it (their payload holds its URL), dead-lettered or not; another
    // page's job stays.
    [Fact]
    public async Task A_released_page_s_jobs_of_every_day_go_and_no_other_page_s_job()
    {
        var ct = TestContext.Current.CancellationToken;
        var pages = Pages();
        var pageId = await ReadNowAsync(pages, Url, transient: true, ct);
        var otherId = PageUrl.PageId("https://news.example.test/a/2");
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

    private sealed class Answer(string name, LegalStage? stage) : IStageReader
    {
        public string Name => name;

        public StageAnswer? Read(string text, IReadOnlyList<string> names) => stage is { } s ? new StageAnswer(s) : null;
    }
}

using System.Net;
using System.Text;
using System.Text.Json;
using Aml.Core.Cases;
using Aml.Core.Pages;
using Aml.Core.Shared;
using Aml.Core.Ports;
using Aml.Core.PublicText;
using Aml.Core.Screening.Stage;
using Aml.Infra.Persistence.Repositories;
using Aml.Infra.Web;
using Aml.Services;
using Aml.Tests.Unit.Screening;
using Dapper;

namespace Aml.Tests.Integration;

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

    private PageService Pages(params IStageReader[] stageReaders) =>
        new(_pages, (url, ct) => WebPages.ReadAsync(_fetcher, url, ct), _clock, stageReaders: stageReaders);

    // Each page judgment as the host's log is told it: the page, the pieces asked, the outcome.
    private readonly List<(string PageId, int Pieces, PageJudgmentStatus Status)> _judgments = [];

    private PageService Judged(IPageJudge judge) =>
        new(_pages, (url, ct) => WebPages.ReadAsync(_fetcher, url, ct), _clock, pageJudge: judge,
            observeJudgment: (pageId, pieces, judgment, _) => _judgments.Add((pageId, pieces, judgment.Status)));

    private BatchService Worker(PageService pages, int maxAttempts = 3) =>
        new(_jobs, _caseService, Aml.Infra.Txt.TxtCaseReader.ReadFiles, new BatchOptions { MaxAttempts = maxAttempts, RetryDelay = TimeSpan.Zero }, _clock, _listService, pages);

    // Each host runs the job types it has the services for (pipeline-api-and-batch.md#durable-batch-execution): a FETCH_PAGE
    // job left on the bank host after the switch to Platform:Url (no page service), and a Case job on the platform (no Case
    // service), are dead-lettered at once, not run.
    [Fact]
    public async Task A_job_type_the_host_has_no_service_for_is_dead_lettered_as_JOB_NOT_ON_THIS_HOST()
    {
        var ct = TestContext.Current.CancellationToken;
        var options = new BatchOptions { RetryDelay = TimeSpan.Zero };
        var (queued, _) = await Pages().SubmitAsync(Url, ct);
        var bankInPlatformMode = new BatchService(_jobs, _caseService, Aml.Infra.Txt.TxtCaseReader.ReadFiles, options, _clock, _listService, pages: null);
        Assert.Equal(1, await bankInPlatformMode.RunOnceAsync(ct));

        var platform = new BatchService(_jobs, cases: null, read: null, options, _clock, pages: Pages());
        var submitted = await platform.SubmitAsync([new BatchItemRequest("s-1", "e-1", CaseFiles())], ct);
        Assert.Equal(1, await platform.RunOnceAsync(ct));

        foreach (var batchId in new[] { queued.BatchId!, submitted.BatchId })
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
        var (queued, isQueued) = await pages.SubmitAsync(Url, ct);
        Assert.True(isQueued);
        Assert.Equal((PageUrl.PageId(Url), Url, PageStatus.Pending), (queued.PageId, queued.Url, queued.Status));

        // The payload names the page and its URL, nothing else.
        await using (var c = await _db.OpenAsync(ct))
            Assert.Equal($"{{\"pageId\":\"{queued.PageId}\",\"url\":\"{Url}\"}}", await c.QuerySingleAsync<string>("SELECT payload FROM job WHERE job_id = @id", new { id = queued.JobId }));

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

        var item = Assert.Single((await Worker(pages).GetAsync(queued.BatchId!, ct))!.Items);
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
        var pages = new PageService(_pages, (url, token) => WebPages.ReadAsync(_fetcher, url, token), _clock, model);
        var (queued, _) = await pages.SubmitAsync(Url, ct);

        await pages.FetchAsync(new PageJob(queued.PageId, Url), queued.JobId!, lastAttempt: true, () => Task.CompletedTask, ct);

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
        var (queued, _) = await pages.SubmitAsync(Url, ct);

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
        var (queued, _) = await pages.SubmitAsync(Url, ct);

        Assert.Equal(1, await Worker(pages).RunOnceAsync(ct));

        var e = Assert.Single(Assert.Single((await pages.GetAsync(queued.PageId, ct))!.Persons!).Events).Event;
        Assert.Equal((NewsEventType.Indictment, "昨日", dateValue), (e.Type, e.Date, e.DateValue?.ToString()));
    }

    [Fact]
    public async Task Two_submits_of_one_url_at_once_queue_one_job()
    {
        var ct = TestContext.Current.CancellationToken;
        var pages = Pages();

        var both = await Task.WhenAll(Task.Run(() => pages.SubmitAsync(Url, ct), ct), Task.Run(() => pages.SubmitAsync(Url, ct), ct));

        Assert.Equal([(PageStatus.Pending, true), (PageStatus.Pending, true)], both.Select(s => (s.Page.Status, s.Queued)));
        Assert.Equal(both[0].Page.JobId, both[1].Page.JobId);
        await using var c = await _db.OpenAsync(ct);
        Assert.Equal(1, await c.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM job WHERE job_type = 'FETCH_PAGE'"));
    }

    // A REFUSED or FAILED outcome is kept as a READ one is: within a day the page is answered as stored, not queued again.
    [Theory]
    [InlineData(false, PageStatus.Failed)]
    [InlineData(true, PageStatus.Refused)]
    public async Task A_page_refused_or_failed_within_a_day_is_answered_as_stored(bool refused, PageStatus outcome)
    {
        var ct = TestContext.Current.CancellationToken;
        if (refused) _web[Url] = (HttpStatusCode.Found, "location:http://169.254.169.254/latest/meta-data/", []);
        else Serve(Url, HttpStatusCode.ServiceUnavailable, "");
        var pages = Pages();
        await pages.SubmitAsync(Url, ct);
        await Worker(pages, maxAttempts: 1).RunOnceAsync(ct);
        _clock.Advance(PageService.MaxAge - TimeSpan.FromSeconds(1));

        var again = await pages.SubmitAsync(Url, ct);

        Assert.Equal((outcome, false), (again.Page.Status, again.Queued));
        await using var c = await _db.OpenAsync(ct);
        Assert.Equal(1, await c.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM job WHERE job_type = 'FETCH_PAGE'"));
    }

    [Fact]
    public async Task A_fresh_page_is_reused_a_page_queued_today_is_not_queued_twice_and_a_stale_one_is_fetched_again()
    {
        var ct = TestContext.Current.CancellationToken;
        var pages = Pages();
        var first = (await pages.SubmitAsync(Url, ct)).Page;
        var again = await pages.SubmitAsync(Url, ct);
        Assert.Equal((first.JobId, true), (again.Page.JobId, again.Queued));

        await Worker(pages).RunOnceAsync(ct);
        _clock.Advance(PageService.MaxAge - TimeSpan.FromSeconds(1));
        var fresh = await pages.SubmitAsync(Url, ct);
        Assert.Equal((PageStatus.Read, false), (fresh.Page.Status, fresh.Queued));

        _clock.Advance(TimeSpan.FromSeconds(1));
        var stale = await pages.SubmitAsync(Url, ct);
        Assert.Equal((PageStatus.Pending, true), (stale.Page.Status, stale.Queued));
        Assert.NotEqual(first.JobId, stale.Page.JobId);
        await using var c = await _db.OpenAsync(ct);
        Assert.Equal(2, await c.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM job WHERE job_type = 'FETCH_PAGE'"));
    }

    [Fact]
    public async Task A_transient_problem_is_retried_and_the_last_attempt_stores_the_page_failed()
    {
        var ct = TestContext.Current.CancellationToken;
        Serve(Url, HttpStatusCode.ServiceUnavailable, "");
        var pages = Pages();
        var queued = (await pages.SubmitAsync(Url, ct)).Page;
        var worker = Worker(pages, maxAttempts: 2);

        await worker.RunOnceAsync(ct);
        var item = Assert.Single((await worker.GetAsync(queued.BatchId!, ct))!.Items);
        Assert.Equal((JobStatus.Pending, 1, "HTTP_STATUS:503"), (item.Status, item.AttemptCount, item.ErrorCode));
        Assert.Equal(PageStatus.Pending, (await pages.GetAsync(queued.PageId, ct))!.Status);

        await worker.RunOnceAsync(ct);
        var page = (await pages.GetAsync(queued.PageId, ct))!;
        Assert.Equal((PageStatus.Failed, "HTTP_STATUS:503", (IReadOnlyList<PagePerson>?)null), (page.Status, page.Problem, page.Persons));
        Assert.Equal(JobStatus.Succeeded, Assert.Single((await worker.GetAsync(queued.BatchId!, ct))!.Items).Status);
    }

    [Fact]
    public async Task A_permanent_problem_refuses_the_page_at_once()
    {
        var ct = TestContext.Current.CancellationToken;
        var pages = Pages();
        var queued = (await pages.SubmitAsync("https://news.example.test/redirect", ct)).Page;
        _web["https://news.example.test/redirect"] = (HttpStatusCode.Found, "location:http://169.254.169.254/latest/meta-data/", []);

        await Worker(pages).RunOnceAsync(ct);
        var page = (await pages.GetAsync(queued.PageId, ct))!;
        Assert.Equal((PageStatus.Refused, "URL_NOT_ALLOWED", (string?)null), (page.Status, page.Problem, page.Text));
        Assert.DoesNotContain(_stub.RequestedUrls, u => u.Host == "169.254.169.254");
        var item = Assert.Single((await Worker(pages).GetAsync(queued.BatchId!, ct))!.Items);
        Assert.Equal((JobStatus.Succeeded, 1), (item.Status, item.AttemptCount));
    }

    [Fact]
    public async Task A_missing_stage_answer_is_retried_and_the_last_attempt_stores_the_reading_with_the_indicator()
    {
        var ct = TestContext.Current.CancellationToken;
        var pages = Pages(new Answer("classifier", LegalStage.Indicted), new Answer("llm", null));
        var queued = (await pages.SubmitAsync(Url, ct)).Page;
        var worker = Worker(pages, maxAttempts: 2);

        await worker.RunOnceAsync(ct);
        Assert.Equal("STAGE_NO_ANSWER", Assert.Single((await worker.GetAsync(queued.BatchId!, ct))!.Items).ErrorCode);
        Assert.Equal(PageStatus.Pending, (await pages.GetAsync(queued.PageId, ct))!.Status);

        await worker.RunOnceAsync(ct);
        var wang = Assert.Single((await pages.GetAsync(queued.PageId, ct))!.Persons!);
        Assert.Equal((LegalStage.Unknown, "STAGE_READER_NO_ANSWER"), (wang.Stage, Assert.Single(wang.StageReasonCodes)));
    }

    [Fact]
    public async Task An_outcome_of_a_job_the_page_is_no_longer_queued_under_is_not_stored()
    {
        var ct = TestContext.Current.CancellationToken;
        var queued = (await Pages().SubmitAsync(Url, ct)).Page;
        Assert.False(await _pages.SaveAsync(queued with { JobId = "another", Status = PageStatus.Refused, Problem = "ROBOTS_DISALLOWED" }, ct));
        Assert.True(await _pages.SaveAsync(queued with { Status = PageStatus.Refused, Problem = "ROBOTS_DISALLOWED", FetchedAt = T0 }, ct));
        var page = (await _pages.GetAsync(queued.PageId, ct))!;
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
        var pages = new PageService(_pages, (_, token) =>
        {
            if (!timesOut) throw new InvalidOperationException("reader broke");
            _clock.Advance(options.Timeout);
            token.ThrowIfCancellationRequested();
            return Task.FromResult(new PageFetch(null, null, null, null, null));
        }, _clock);
        var queued = (await pages.SubmitAsync(Url, ct)).Page;

        await new BatchService(_jobs, _caseService, Aml.Infra.Txt.TxtCaseReader.ReadFiles, options, _clock, _listService, pages).RunOnceAsync(ct);
        var item = Assert.Single(await _jobs.ListItemsAsync(queued.BatchId!, ct));
        Assert.Equal((JobStatus.DeadLetter, code), (item.Status, item.ErrorCode));
        var page = (await pages.GetAsync(queued.PageId, ct))!;
        Assert.Equal((PageStatus.Failed, code, queued.JobId, _clock.GetUtcNow()), (page.Status, page.Problem, page.JobId, page.FetchedAt));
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
        var pages = new PageService(_pages, (_, token) =>
        {
            stopping.Cancel(); // the host stops while the page is fetched
            token.ThrowIfCancellationRequested();
            return Task.FromResult(new PageFetch(null, null, null, null, null));
        }, _clock);
        var queued = (await pages.SubmitAsync(Url, ct)).Page;
        switch (code)
        {
            case "LEASE_EXPIRED":
                Assert.Single(await _jobs.ClaimAsync("dead-worker", 1, T0, T0.AddMinutes(1), ct)); // attempt 1 of 1, its worker gone
                _clock.Advance(TimeSpan.FromMinutes(2));
                Assert.Equal(0, await new BatchService(_jobs, _caseService, Aml.Infra.Txt.TxtCaseReader.ReadFiles, options, _clock, _listService, pages).RunOnceAsync(ct));
                break;
            case "RELEASE_LIMIT":
                var worker = new BatchService(_jobs, _caseService, Aml.Infra.Txt.TxtCaseReader.ReadFiles, options, _clock, _listService, pages);
                Assert.Equal(1, await worker.RunOnceAsync(stopping.Token));
                await worker.DrainAsync(ct);
                break;
            default:
                Assert.Equal(1, await new BatchService(_jobs, _caseService, Aml.Infra.Txt.TxtCaseReader.ReadFiles, options, _clock, _listService, pages: null).RunOnceAsync(ct));
                break;
        }

        var item = Assert.Single(await _jobs.ListItemsAsync(queued.BatchId!, ct));
        Assert.Equal((JobStatus.DeadLetter, code), (item.Status, item.ErrorCode));
        var page = (await pages.GetAsync(queued.PageId, ct))!;
        Assert.Equal((PageStatus.Failed, code, queued.JobId, _clock.GetUtcNow()), (page.Status, page.Problem, page.JobId, page.FetchedAt));
        var again = await pages.SubmitAsync(Url, ct);
        Assert.Equal((PageStatus.Failed, false, queued.JobId), (again.Page.Status, again.Queued, again.Page.JobId));
    }

    // A dead FETCH_PAGE job rerun (POST /api/batches/{id}/rerun): until the rerun stores its outcome the page reads FAILED with
    // the dead job's code (and a submit that day is answered with it, not queued); the rerun, under the same job, stores READ.
    [Fact]
    public async Task A_dead_page_job_rerun_leaves_the_page_failed_until_it_stores_its_outcome()
    {
        var ct = TestContext.Current.CancellationToken;
        var pages = Pages();
        var queued = (await pages.SubmitAsync(Url, ct)).Page;
        await new BatchService(_jobs, _caseService, Aml.Infra.Txt.TxtCaseReader.ReadFiles, new BatchOptions(), _clock, _listService, pages: null).RunOnceAsync(ct);

        Assert.Equal(1, await _jobs.RerunAsync(queued.BatchId!, _clock.GetUtcNow(), ct));
        var pending = (await pages.GetAsync(queued.PageId, ct))!;
        Assert.Equal((PageStatus.Failed, "JOB_NOT_ON_THIS_HOST"), (pending.Status, pending.Problem));
        var submitted = await pages.SubmitAsync(Url, ct);
        Assert.Equal((PageStatus.Failed, false), (submitted.Page.Status, submitted.Queued));

        Assert.Equal(1, await Worker(pages).RunOnceAsync(ct));

        var page = (await pages.GetAsync(queued.PageId, ct))!;
        Assert.Equal((PageStatus.Read, (string?)null, queued.JobId, "王大明"), (page.Status, page.Problem, page.JobId, Assert.Single(page.Persons!).Name));
        Assert.Equal(JobStatus.Succeeded, Assert.Single(await _jobs.ListItemsAsync(queued.BatchId!, ct)).Status);
    }

    // A page read before and queued again on a later day keeps its earlier reading until the new fetch stores its outcome; a
    // new fetch that fails on its last attempt replaces it (one row a URL, its latest fetch), and a Case naming the page then
    // finds it FAILED with its problem (PAGE_UNUSABLE), not the earlier reading.
    [Fact]
    public async Task A_read_page_fetched_again_whose_new_fetch_fails_is_failed_and_unusable()
    {
        var ct = TestContext.Current.CancellationToken;
        var pages = Pages();
        var first = (await pages.SubmitAsync(Url, ct)).Page;
        await Worker(pages, maxAttempts: 1).RunOnceAsync(ct);
        Assert.Equal(PageStatus.Read, (await pages.GetAsync(first.PageId, ct))!.Status);

        _clock.Advance(PageService.MaxAge);
        Serve(Url, HttpStatusCode.ServiceUnavailable, "");
        var requeued = await pages.SubmitAsync(Url, ct);
        Assert.Equal((PageStatus.Pending, true), (requeued.Page.Status, requeued.Queued));
        var pending = (await pages.GetAsync(first.PageId, ct))!;
        Assert.Equal((PageStatus.Pending, "被告王大明（男，45歲）涉嫌詐欺，遭臺北地檢署提起公訴。"), (pending.Status, pending.Text)); // the earlier fetch stays until the new one is stored
        Assert.Equal([first.PageId], (await pages.PinAsync([first.PageId], ct)).NotReady);

        await Worker(pages, maxAttempts: 1).RunOnceAsync(ct);

        var page = (await pages.GetAsync(first.PageId, ct))!;
        Assert.Equal((PageStatus.Failed, "HTTP_STATUS:503", (string?)null, (IReadOnlyList<PagePerson>?)null), (page.Status, page.Problem, page.Text, page.Persons));
        var pinned = await pages.PinAsync([first.PageId], ct);
        Assert.Equal((0, new UnusablePage(first.PageId, "FAILED", "HTTP_STATUS:503")), (pinned.Files.Count, Assert.Single(pinned.Unusable)));
    }

    // A page read before, queued again, whose new job dies: FAILED with the job's error and nothing of the earlier fetch, as a
    // page not read holds (the bank refuses a FAILED page from the platform that carries a text, a reading or a date).
    [Fact]
    public async Task A_read_page_queued_again_whose_job_dies_keeps_nothing_of_the_earlier_fetch()
    {
        var ct = TestContext.Current.CancellationToken;
        Serve(Url, HttpStatusCode.OK, Article.Replace("<body>", "<head><meta property='article:published_time' content='2026-11-03'></head><body>", StringComparison.Ordinal));
        var pages = Pages();
        var first = (await pages.SubmitAsync(Url, ct)).Page;
        await Worker(pages).RunOnceAsync(ct);
        Assert.Equal((PageStatus.Read, PublicationSource.Metadata), ((await pages.GetAsync(first.PageId, ct))!.Status, (await pages.GetAsync(first.PageId, ct))!.PublishedOnSource));

        _clock.Advance(PageService.MaxAge);
        var requeued = (await pages.SubmitAsync(Url, ct)).Page;
        await new BatchService(_jobs, _caseService, Aml.Infra.Txt.TxtCaseReader.ReadFiles, new BatchOptions(), _clock, _listService, pages: null).RunOnceAsync(ct);

        Assert.Equal(new PageRecord(first.PageId, Url, PageStatus.Failed, _clock.GetUtcNow(), requeued.JobId, requeued.BatchId, "JOB_NOT_ON_THIS_HOST", FetchedAt: _clock.GetUtcNow()),
            await pages.GetAsync(first.PageId, ct));
    }

    // A crash after the page is stored and before its job is completed: the job's lease expires, it runs again, and stores
    // the same page under the same job, once.
    [Fact]
    public async Task A_job_replayed_after_its_page_was_stored_stores_one_page_with_the_same_result()
    {
        var ct = TestContext.Current.CancellationToken;
        var pages = Pages();
        var queued = (await pages.SubmitAsync(Url, ct)).Page;
        var claimed = Assert.Single(await _jobs.ClaimAsync("crashed-worker", 1, T0, T0.AddMinutes(5), ct));
        await pages.FetchAsync(new PageJob(queued.PageId, Url), claimed.JobId, lastAttempt: false, () => Task.CompletedTask, ct);
        var stored = (await pages.GetAsync(queued.PageId, ct))!;
        Assert.Equal(PageStatus.Read, stored.Status);

        _clock.Advance(TimeSpan.FromMinutes(6)); // the lease has expired; its retry delay is zero
        Assert.Equal(1, await Worker(pages).RunOnceAsync(ct)); // reclaimed and, its retry delay zero, run again

        var replayed = (await pages.GetAsync(queued.PageId, ct))!;
        Assert.Equal(JsonSerializer.Serialize(stored with { FetchedAt = null }, CaseJson.Options), JsonSerializer.Serialize(replayed with { FetchedAt = null }, CaseJson.Options));
        var item = Assert.Single(await _jobs.ListItemsAsync(queued.BatchId!, ct));
        Assert.Equal((JobStatus.Succeeded, 2), (item.Status, item.AttemptCount));
        await using var c = await _db.OpenAsync(ct);
        Assert.Equal((1, 1), (await c.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM web_page"), await c.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM job WHERE job_type = 'FETCH_PAGE'")));
    }

    [Fact]
    public async Task A_fetch_page_job_whose_payload_cannot_be_read_is_dead_lettered()
    {
        var ct = TestContext.Current.CancellationToken;
        await _jobs.EnqueueAsync("j1", PageService.FetchPage, "b1", "k1", "{\"pageId\":null}", T0, ct);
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
        var queued = (await pages.SubmitAsync(Url, ct)).Page;

        Assert.Equal(1, await Worker(pages).RunOnceAsync(ct));

        var page = (await pages.GetAsync(queued.PageId, ct))!;
        var judgment = page.Judgment!;
        Assert.Equal((PageJudgmentStatus.Judged, (PageCategory?)PageCategory.Crime, false, (PageTier?)PageTier.Key, "fake:0123456789ab"),
            (judgment.Status, judgment.Category, judgment.Organised, judgment.Tier, judgment.Version));
        Assert.Equal([new PageParty("王大明", PagePartyKind.Person)], judgment.Parties); // 林志強 is not written on the page
        Assert.Equal(["被告王大明（男，45歲）涉嫌詐欺，遭臺北地檢署提起公訴。"], judge.Sent);
        Assert.Equal([new BatchOptions().Timeout - PageService.JudgmentMargin], judge.Limits); // the job's deadline less the margin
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
        var queued = (await pages.SubmitAsync(Url, ct)).Page;
        var worker = Worker(pages, maxAttempts: 2);

        await worker.RunOnceAsync(ct);
        Assert.Equal("STAGE_NO_ANSWER", Assert.Single((await worker.GetAsync(queued.BatchId!, ct))!.Items).ErrorCode);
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
        var queued = (await pages.SubmitAsync(Url, ct)).Page;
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
        var queued = (await pages.SubmitAsync(Url, ct)).Page;

        await pages.FetchAsync(new PageJob(queued.PageId, Url), queued.JobId!, lastAttempt: true, () => Task.CompletedTask, ct,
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
        var queued = (await pages.SubmitAsync(Url, ct)).Page;

        await pages.FetchAsync(new PageJob(queued.PageId, Url), queued.JobId!, lastAttempt: true, () => Task.CompletedTask, ct, deadline: _clock.GetUtcNow() + TimeSpan.FromSeconds(16));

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
        var queued = (await pages.SubmitAsync(Url, ct)).Page;

        await Worker(pages, maxAttempts: 1).RunOnceAsync(ct);

        var item = Assert.Single((await Worker(pages).GetAsync(queued.BatchId!, ct))!.Items);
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
        var queued = (await pages.SubmitAsync(Url, ct)).Page;

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            pages.FetchAsync(new PageJob(queued.PageId, Url), queued.JobId!, lastAttempt: true, () => Task.CompletedTask, job.Token));

        Assert.Single(judge.Sent);
        Assert.Equal(PageStatus.Pending, (await pages.GetAsync(queued.PageId, ct))!.Status);
        Assert.Empty(_judgments);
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

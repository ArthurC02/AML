using System.Net;
using System.Text;
using System.Text.Json;
using Aml.Core.PublicTextReading.Pages;
using Aml.Core.PublicTextReading.Stages;
using Aml.Infra.PublicTextReading.Persistence;
using Aml.Infra.PublicTextReading.Web;
using Aml.Infra.PublicTextReading.Web.Fetch;
using Aml.Services.Cases.CaseJobs;
using Aml.Services.Jobs;
using Aml.Services.Ports;
using Aml.Services.PublicTextReading.Pages;
using Dapper;

namespace Aml.Tests.Architecture.PublicTextReading;

/// <summary>
/// Pages received by URL on SQLite (external-sources.md#received-url-source-2) under retries, deadlines and the one-day
/// bound: concurrent submits, reuse within a day, transient problems retried and the last attempt stored, a job replayed
/// after its lease expired, dying jobs, the judgment's deadline and cancellation, and the store's lists of 500.
/// </summary>
[Architecture(typeof(PageReceiver), typeof(PageFetcher))]
public sealed class PageRetryTests : ServiceTestBase
{
    private const string Url = "https://news.example.test/a/1";
    private const string Article = "<html><body><article><p>被告王大明（男，45歲）涉嫌詐欺，遭臺北地檢署提起公訴。</p></article></body></html>";

    private readonly PageStore _pages;
    private readonly ManualTimeProvider _clock = new(T0);
    private readonly Dictionary<string, (HttpStatusCode Status, string Type, byte[] Body)> _web = new(StringComparer.Ordinal);
    private readonly WebStub _stub;
    private readonly PoliteFetcher _fetcher;

    public PageRetryTests()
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

        Assert.Equal((new PageReceipt(PageId.Of(Url), Url, PageStatus.Read, T0, FetchedAt: T0), 1), (again, await PageJobsAsync(ct)));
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
        await new JobDispatcher(_jobs, new BatchOptions(), _clock, Analyses()).RunOnceAsync(ct);

        Assert.Equal((new PageReceipt(pageId, Url, PageStatus.Pending, _clock.GetUtcNow()), 1), (receipt, await PageJobsAsync(ct)));
        Assert.Equal(new PageUnderJob(new PageRecord(pageId, Url, PageStatus.Failed, _clock.GetUtcNow(), "JOB_NOT_ON_THIS_HOST", FetchedAt: _clock.GetUtcNow()),
            requeued.JobId, requeued.BatchId), await pages.StoredAsync(pageId, ct));
    }

    /// <summary>The store, counting its calls: each a transaction (or one read).</summary>
    private sealed class CountingStore(IPageStore inner) : IPageStore
    {
        public List<string> Calls { get; } = [];

        public Task<PageUnderJob?> GetAsync(PageId pageId, CancellationToken ct) { Calls.Add(nameof(GetAsync)); return inner.GetAsync(pageId, ct); }
        public Task<IReadOnlyList<PageUnderJob>> GetAllAsync(IReadOnlyList<PageId> pageIds, CancellationToken ct) { Calls.Add(nameof(GetAllAsync)); return inner.GetAllAsync(pageIds, ct); }
        public Task<IReadOnlyList<PageReceipt>> GetReceiptsAsync(IReadOnlyList<PageId> pageIds, CancellationToken ct) { Calls.Add(nameof(GetReceiptsAsync)); return inner.GetReceiptsAsync(pageIds, ct); }
        public Task<IReadOnlyList<StoredPage>> SubmittedAsync(IReadOnlyList<PageId> pageIds, bool transient, DateTimeOffset before, CancellationToken ct)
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
        public Task ReleaseAsync(IReadOnlyList<PageId> pageIds, DateTimeOffset before, CancellationToken ct) { Calls.Add(nameof(ReleaseAsync)); return inner.ReleaseAsync(pageIds, before, ct); }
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
        var item = Assert.Single((await Batches(_clock).GetAsync((await pages.StoredAsync(queued.PageId, ct)).BatchId!, ct))!.Items);
        Assert.Equal((JobStatus.Pending, 1, "HTTP_STATUS:503"), (item.Status, item.AttemptCount, item.ErrorCode));
        Assert.Equal(PageStatus.Pending, (await pages.GetAsync(queued.PageId, ct))!.Status);

        await worker.RunOnceAsync(ct);
        var page = (await pages.GetAsync(queued.PageId, ct))!;
        Assert.Equal((PageStatus.Failed, "HTTP_STATUS:503", (IReadOnlyList<PagePerson>?)null), (page.Status, page.Problem, page.Persons));
        Assert.Equal(JobStatus.Succeeded, Assert.Single((await Batches(_clock).GetAsync((await pages.StoredAsync(queued.PageId, ct)).BatchId!, ct))!.Items).Status);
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
        var item = Assert.Single((await Batches(_clock).GetAsync((await pages.StoredAsync(queued.PageId, ct)).BatchId!, ct))!.Items);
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
        Assert.Equal("STAGE_NO_ANSWER", Assert.Single((await Batches(_clock).GetAsync((await pages.StoredAsync(queued.PageId, ct)).BatchId!, ct))!.Items).ErrorCode);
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
        Assert.False(await _pages.SaveAsync(queued with { JobId = new JobId("another"), Page = queued.Page with { Status = PageStatus.Refused, Problem = "ROBOTS_DISALLOWED" } }, ct));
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

        await new JobDispatcher(_jobs, options, _clock, Analyses(), pages.Fetcher).RunOnceAsync(ct);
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
                Assert.Equal(0, await new JobDispatcher(_jobs, options, _clock, Analyses(), pages.Fetcher).RunOnceAsync(ct));
                break;
            case "RELEASE_LIMIT":
                var worker = new JobDispatcher(_jobs, options, _clock, Analyses(), pages.Fetcher);
                Assert.Equal(1, await worker.RunOnceAsync(stopping.Token));
                await worker.DrainAsync(ct);
                break;
            default:
                Assert.Equal(1, await new JobDispatcher(_jobs, options, _clock, Analyses()).RunOnceAsync(ct));
                break;
        }

        var item = Assert.Single(await _jobs.ListItemsAsync(queued.BatchId!, ct));
        Assert.Equal((JobStatus.DeadLetter, code), (item.Status, item.ErrorCode));
        var stored = await pages.StoredAsync(queued.Page.PageId, ct);
        Assert.Equal((PageStatus.Failed, code, queued.JobId, _clock.GetUtcNow()), (stored.Page.Status, stored.Page.Problem, stored.JobId, stored.Page.FetchedAt));
        var again = await pages.SubmitOneAsync(Url, transient: false, ct);
        Assert.Equal((PageStatus.Failed, 1), (again.Status, await PageJobsAsync(ct)));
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
        await new JobDispatcher(_jobs, new BatchOptions(), _clock, Analyses()).RunOnceAsync(ct);

        Assert.Equal(new PageUnderJob(new PageRecord(first.PageId, Url, PageStatus.Failed, _clock.GetUtcNow(), "JOB_NOT_ON_THIS_HOST", FetchedAt: _clock.GetUtcNow()),
            requeued.JobId, requeued.BatchId), await pages.StoredAsync(first.PageId, ct));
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
        var worker = new JobDispatcher(new ScriptedQueue(_jobs, completeFailures: 1), new BatchOptions { RetryDelay = TimeSpan.Zero }, _clock, Analyses(), pages.Fetcher);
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
    public async Task A_missing_judgment_answer_is_retried_and_the_last_attempt_stores_it_unanswered()
    {
        var ct = TestContext.Current.CancellationToken;
        var judge = new PageJudge(null);
        var pages = Judged(judge);
        var queued = (await pages.SubmittedPageAsync(Url, transient: false, ct));
        var worker = Worker(pages, maxAttempts: 2);

        await worker.RunOnceAsync(ct);
        Assert.Equal("STAGE_NO_ANSWER", Assert.Single((await Batches(_clock).GetAsync((await pages.StoredAsync(queued.PageId, ct)).BatchId!, ct))!.Items).ErrorCode);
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

        var item = Assert.Single((await Batches(_clock).GetAsync((await pages.StoredAsync(queued.PageId, ct)).BatchId!, ct))!.Items);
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
    private static async Task<PageId> ReadNowAsync(LocalPages pages, string url, bool transient, CancellationToken ct)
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
        PageId[] ids = [.. urls.Select(PageId.Of), .. Enumerable.Range(1, 200).Select(i => PageId.Parse(i.ToString("x64", System.Globalization.CultureInfo.InvariantCulture)))];

        var found = await _pages.GetAllAsync(ids, ct);
        var receipts = await _pages.GetReceiptsAsync(ids, ct);

        var stored = urls.Select(u => PageId.Of(u).ToString()).Order(StringComparer.Ordinal);
        Assert.Equal(stored, found.Select(p => p.Page.PageId.ToString()).Order(StringComparer.Ordinal));
        Assert.Equal(stored, receipts.Select(p => p.PageId.ToString()).Order(StringComparer.Ordinal));
    }

    private async Task<int> PageJobsAsync(CancellationToken ct)
    {
        await using var c = await _db.OpenAsync(ct);
        return await c.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM job WHERE job_type = 'FETCH_PAGE'");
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

        await pages.ReleaseAsync([PageId.Parse(new string('0', 64))], ct);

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
        Assert.Equal(JsonSerializer.Serialize(stored.Page with { FetchedAt = null }, AmlJson.Options), JsonSerializer.Serialize(replayed.Page with { FetchedAt = null }, AmlJson.Options));
        var item = Assert.Single(await _jobs.ListItemsAsync((await pages.StoredAsync(queued.PageId, ct)).BatchId!, ct));
        Assert.Equal((JobStatus.Succeeded, 2), (item.Status, item.AttemptCount));
        await using var c = await _db.OpenAsync(ct);
        Assert.Equal((1, 1), (await c.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM web_page"), await c.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM job WHERE job_type = 'FETCH_PAGE'")));
    }
}

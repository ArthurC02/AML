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

    private sealed class CountingStore(IPageStore inner) : IPageStore
    {
        public List<string> Calls { get; } = [];

        public Task<PageUnderJob?> GetAsync(PageId pageId, CancellationToken ct) { Calls.Add(nameof(GetAsync)); return inner.GetAsync(pageId, ct); }
        public Task<IReadOnlyList<PageUnderJob>> GetAllAsync(IReadOnlyList<PageId> pageIds, CancellationToken ct) { Calls.Add(nameof(GetAllAsync)); return inner.GetAllAsync(pageIds, ct); }
        public Task<IReadOnlyList<PageReceipt>> GetReceiptsAsync(IReadOnlyList<PageId> pageIds, CancellationToken ct) { Calls.Add(nameof(GetReceiptsAsync)); return inner.GetReceiptsAsync(pageIds, ct); }
        public Task<IReadOnlyList<StoredPage>> SubmittedAsync(IReadOnlyList<PageId> pageIds, bool transient, DateTimeOffset now, DateTimeOffset before, CancellationToken ct)
        {
            Calls.Add(nameof(SubmittedAsync));
            return inner.SubmittedAsync(pageIds, transient, now, before, ct);
        }
        public Task<IReadOnlyList<PageReceipt>> QueueAsync(IReadOnlyList<(PageReceipt Page, NewJob Job)> pages, bool transient, CancellationToken ct)
        {
            Calls.Add(nameof(QueueAsync));
            return inner.QueueAsync(pages, transient, ct);
        }
        public Task<bool> SaveAsync(PageUnderJob stored, CancellationToken ct) { Calls.Add(nameof(SaveAsync)); return inner.SaveAsync(stored, ct); }
        public Task<int> QueueStrandedAsync(DateTimeOffset before, Func<PageReceipt, NewJob> job, CancellationToken ct) { Calls.Add(nameof(QueueStrandedAsync)); return inner.QueueStrandedAsync(before, job, ct); }
    }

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
            stopping.Cancel();
            token.ThrowIfCancellationRequested();
            return Task.FromResult(new PageFetch(null, null, null, null, null));
        }, _clock);
        var queued = await pages.StoredAsync((await pages.SubmitOneAsync(Url, transient: false, ct)).PageId, ct);
        switch (code)
        {
            case "LEASE_EXPIRED":
                Assert.Single(await _jobs.ClaimAsync("dead-worker", 1, T0, T0.AddMinutes(1), ct));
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
        Assert.Equal([(queued.PageId, 1, PageJudgmentStatus.Unanswered), (queued.PageId, 1, PageJudgmentStatus.Unanswered)], _judgments);
    }

    private const string LongArticle = "被告王大明涉嫌詐欺，遭臺北地檢署提起公訴。";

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

    [Fact]
    public async Task A_deadline_reached_between_pieces_leaves_the_page_unanswered_and_no_further_call_is_made()
    {
        var ct = TestContext.Current.CancellationToken;
        Serve(Url, HttpStatusCode.OK, $"<html><body><article><p>{LongArticle}{new string('甲', 9000)}</p></article></body></html>");
        var judge = new PageJudge(new PageJudgeAnswer(PageCategory.Crime, false, []), onCall: _ => _clock.Advance(TimeSpan.FromSeconds(10)));
        var pages = Judged(judge);
        var queued = (await pages.SubmittedPageAsync(Url, transient: false, ct));

        await pages.FetchAsync(new PageJob(queued.PageId, Url), (await pages.StoredAsync(queued.PageId, ct)).JobId!, lastAttempt: true, () => Task.CompletedTask, ct, deadline: _clock.GetUtcNow() + TimeSpan.FromSeconds(16));

        Assert.Equal([TimeSpan.FromSeconds(11)], judge.Limits);
        var page = (await pages.GetAsync(queued.PageId, ct))!;
        Assert.Equal((PageStatus.Read, PageJudgmentStatus.Unanswered), (page.Status, page.Judgment!.Status));
        Assert.Equal([(queued.PageId, 1, PageJudgmentStatus.Unanswered)], _judgments);
    }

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

        _clock.Advance(TimeSpan.FromMinutes(6));
        Assert.Equal(1, await Worker(pages).RunOnceAsync(ct));

        var replayed = await pages.StoredAsync(queued.PageId, ct);
        Assert.Equal(claimed.JobId, replayed.JobId);
        Assert.Equal(JsonSerializer.Serialize(stored.Page with { FetchedAt = null }, AmlJson.Options), JsonSerializer.Serialize(replayed.Page with { FetchedAt = null }, AmlJson.Options));
        var item = Assert.Single(await _jobs.ListItemsAsync((await pages.StoredAsync(queued.PageId, ct)).BatchId!, ct));
        Assert.Equal((JobStatus.Succeeded, 2), (item.Status, item.AttemptCount));
        await using var c = await _db.OpenAsync(ct);
        Assert.Equal((1, 1), (await c.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM web_page"), await c.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM job WHERE job_type = 'FETCH_PAGE'")));
    }
}

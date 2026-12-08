using System.Diagnostics;
using Aml.Core.Cases;
using Aml.Core.CaseState;
using Aml.Core.Pages;
using Aml.Core.Ports;
using Aml.Core.Retrieval;
using Aml.Infra.Persistence.Repositories;
using Aml.Infra.Txt;
using Aml.Services;
using Dapper;

namespace Aml.Tests.Integration;

/// <summary>
/// The grounding search's SEARCH_WEB job on SQLite (external-sources.md#grounding-search-source-3): a run queued with its job,
/// the queries sent to a fake provider, the kept pages fetched by their own FETCH_PAGE jobs while the search job defers
/// itself, the pages the gate lets through pinned into a new revision, a dead job's run FAILED, and the subject's name only
/// in the queries and the stored run. Invented names; pages served from memory.
/// </summary>
public sealed class SearchTests : ServiceTestBase
{
    private const string Name = "司徒標記";
    private const string Host = "news.example.test";

    private readonly ManualTimeProvider _clock = new(T0);
    private readonly PageStore _pageStore;
    private readonly SearchStore _searches;
    private readonly Dictionary<string, string> _texts = new(StringComparer.Ordinal);
    private readonly Dictionary<string, string> _redirects = new(StringComparer.Ordinal);
    private readonly List<(string SearchId, SearchRunStatus Status, int Sent, int Kept)> _observed = [];

    public SearchTests()
    {
        _pageStore = new PageStore(_db);
        _searches = new SearchStore(_db);
        _texts[$"https://{Host}/s/1"] = $"〔本報記者／臺北報導〕被告{Name}涉嫌詐欺，遭臺北地檢署提起公訴。";
    }

    /// <summary>Answers every query with the results given, and records each query sent.</summary>
    private sealed class FakeSearch(Func<string, IReadOnlyList<WebSearchResult>> answer) : IWebSearch
    {
        public List<string> Queries { get; } = [];
        public string Provider => "fake";

        public Task<WebSearchAnswer> SearchAsync(string query, int count, TimeSpan timeout, CancellationToken ct)
        {
            lock (Queries) Queries.Add(query);
            return Task.FromResult(new WebSearchAnswer(answer(query)));
        }
    }

    /// <summary>NONE for a text holding 天氣, else CRIME.</summary>
    private sealed class FakeJudge : IPageJudge
    {
        public string Version => "fake";

        public Task<PageJudgeAnswer?> JudgeAsync(string text, TimeSpan timeout, CancellationToken ct) =>
            Task.FromResult<PageJudgeAnswer?>(new(text.Contains("天氣", StringComparison.Ordinal) ? PageCategory.None : PageCategory.Crime, false, []));
    }

    private static IReadOnlyList<WebSearchResult> Results(params string[] urls) => [.. urls.Select((u, i) => new WebSearchResult(i + 1, u, "標題", "摘要"))];

    // A page served from memory: its text, at the URL it redirects to when one is given, or robots.txt refusing it when none is served.
    private PageService Pages(IPageJudge? judge = null) =>
        new(_pageStore, (url, _) => Task.FromResult(_texts.TryGetValue(url.AbsoluteUri, out var text)
            ? new PageFetch(_redirects.GetValueOrDefault(url.AbsoluteUri, url.AbsoluteUri), "text/html", PageSnapshots.TextHash(text), "標題", text)
            : new PageFetch(url.AbsoluteUri, "text/html", null, null, null, PageProblems.RobotsDisallowed)), _clock, pageJudge: judge);

    private SearchService Search(PageService pages, IWebSearch? search, params string[] allowed) => Search(pages, search, _cases, TxtCaseReader.ReadFiles, allowed);

    private SearchService Search(PageService pages, IWebSearch? search, ICaseStore cases, Func<IReadOnlyDictionary<string, string>, CaseInput> readCase, params string[] allowed) =>
        new(_searches, cases, _caseService, pages, readCase, new SearchOptions { AllowedHosts = allowed }, _clock, search,
            (id, status, sent, kept) => { lock (_observed) _observed.Add((id, status, sent, kept)); });

    /// <summary>
    /// The Case store, writing once right after the first read of the Case or of its latest input once armed, whichever comes
    /// first: so the write lands between the search's two reads in either order.
    /// </summary>
    private sealed class WriteBetweenTheReads(ICaseStore inner) : ICaseStore
    {
        private Func<Task>? _pending;

        public void Arm(Func<Task> writeOnce) => _pending = writeOnce;

        public async Task<IReadOnlyDictionary<string, string>?> LatestInputAsync(string caseId, CancellationToken ct) =>
            await AfterFirstRead(await inner.LatestInputAsync(caseId, ct));

        public async Task<CaseRecord?> GetAsync(string caseId, CancellationToken ct) => await AfterFirstRead(await inner.GetAsync(caseId, ct));

        private async Task<T> AfterFirstRead<T>(T read)
        {
            if (Interlocked.Exchange(ref _pending, null) is { } write) await write();
            return read;
        }

        public Task<CaseRecord> CreateAsync(CaseRecord record, CancellationToken ct) => inner.CreateAsync(record, ct);
        public Task<bool> AcceptAnalysisAsync(AnalysisRecord analysis, CaseStatus status, IReadOnlyDictionary<string, string>? files, CancellationToken ct) =>
            inner.AcceptAnalysisAsync(analysis, status, files, ct);
        public Task<AnalysisRecord?> GetAnalysisAsync(string caseId, int revision, CancellationToken ct) => inner.GetAnalysisAsync(caseId, revision, ct);
        public Task<IReadOnlyList<RevisionLine>> RevisionsAsync(string caseId, CancellationToken ct) => inner.RevisionsAsync(caseId, ct);
        public Task<IReadOnlyList<CaseRecord>> SearchAsync(string? subjectRef, string? triggerEventId, (DateTimeOffset At, string Id)? after, int limit, CancellationToken ct) =>
            inner.SearchAsync(subjectRef, triggerEventId, after, limit, ct);
        public Task<IReadOnlyList<(string CaseId, IReadOnlyDictionary<string, string> Files)>> LatestInputsAsync(CancellationToken ct) => inner.LatestInputsAsync(ct);
    }

    private BatchService Worker(PageService pages, SearchService? searches, int maxAttempts = 3) =>
        new(_jobs, _caseService, TxtCaseReader.ReadFiles, new BatchOptions { MaxAttempts = maxAttempts, RetryDelay = TimeSpan.Zero }, _clock, _listService, pages, searches);

    private async Task<string> CaseAsync(CancellationToken ct)
    {
        var files = ListSearchFiles.Case(Name);
        return (await _caseService.CreateAsync("s-search", "e-search", TxtCaseReader.ReadFiles(files), ct, files)).CaseId;
    }

    private async Task<SearchRun> RunUntilSettledAsync(BatchService worker, string searchId, CancellationToken ct)
    {
        for (var round = 0; round < 6; round++)
        {
            await worker.RunOnceAsync(ct);
            if ((await _searches.GetAsync(searchId, ct))!.Status is SearchRunStatus.Completed or SearchRunStatus.Failed) break;
        }
        return (await _searches.GetAsync(searchId, ct))!;
    }

    private static (string Outcome, string? Use) Outcome(SearchResult r) => (Aml.Core.Shared.EnumCodes.Code(r.Outcome), r.Use is { } u ? Aml.Core.Shared.EnumCodes.Code(u) : null);

    // queued → waiting for pages (the job deferred, its attempt given back) → the pages read by their own jobs → re-analysed
    // as revision 2, the found page's person a hit with retrieval mode SOURCE_SEARCH.
    [Fact]
    public async Task A_search_run_goes_from_queued_to_waiting_for_its_pages_to_a_new_revision_with_the_found_page()
    {
        var ct = TestContext.Current.CancellationToken;
        var caseId = await CaseAsync(ct);
        var provider = new FakeSearch(_ => Results($"https://{Host}/s/1", "https://blog.example.org/x"));
        var pages = Pages();
        var searches = Search(pages, provider, Host);
        var run = (await searches.SubmitAsync(caseId, ct))!;
        Assert.Equal((SearchRunStatus.Queued, caseId), (run.Status, run.CaseId));

        var worker = Worker(pages, searches);
        Assert.Equal(1, await worker.RunOnceAsync(ct));
        var waiting = (await _searches.GetAsync(run.SearchId, ct))!;
        Assert.Equal((SearchRunStatus.Waiting, "fake"), (waiting.Status, waiting.Provider));
        Assert.Equal([$"\"{Name}\" (詐欺 OR 洗錢 OR 貪污 OR 賄賂 OR 背信)", $"\"{Name}\" (起訴 OR 判決 OR 通緝 OR 羈押 OR 地檢署)"], provider.Queries);
        Assert.Equal([("KEPT", null), ("NOT_ALLOWED", null), ("DUPLICATE_URL", null), ("NOT_ALLOWED", null)], waiting.Results!.Select(Outcome));
        Assert.Equal(PageStatus.Pending, waiting.Results![0].PageStatus);
        var job = Assert.Single((await worker.GetAsync(run.BatchId, ct))!.Items);
        Assert.Equal((JobStatus.Pending, "SEARCH_PAGES_PENDING", 0), (job.Status, job.ErrorCode, job.AttemptCount));

        var done = await RunUntilSettledAsync(worker, run.SearchId, ct);

        Assert.Equal((SearchRunStatus.Completed, 2, (string?)null), (done.Status, done.Revision, done.Problem));
        Assert.Equal([("KEPT", "PINNED"), ("NOT_ALLOWED", null), ("DUPLICATE_URL", null), ("NOT_ALLOWED", null)], done.Results!.Select(Outcome));
        Assert.Equal(PageStatus.Read, done.Results![0].PageStatus);
        job = Assert.Single((await worker.GetAsync(run.BatchId, ct))!.Items);
        Assert.Equal((JobStatus.Succeeded, caseId, 2, 1), (job.Status, job.CaseId, job.AnalysisRevision, job.AttemptCount));
        var revision = (await _cases.GetAnalysisAsync(caseId, 2, ct))!;
        var person = Assert.Single(Assert.Single(revision.Result.Pages!).Persons);
        Assert.Equal((Name, RetrievalMode.SourceSearch, true), (person.Name, person.Mode, person.Candidate));
        Assert.Contains(revision.Result.Hits, h => h.Profile.ProfileKey == person.ProfileKey);
        Assert.Contains(revision.Lineage!.InputFiles, f => f.Name == PageSnapshots.FoundFileName(done.Results![0].PageId!));
        // Each change of state told to the host's log: queued, waiting (2 queries sent, 1 page kept), completed.
        Assert.Equal([(run.SearchId, SearchRunStatus.Queued, 0, 0), (run.SearchId, SearchRunStatus.Waiting, 2, 1), (run.SearchId, SearchRunStatus.Completed, 2, 1)], _observed);
    }

    // The Gemini provider on the job's path (external-sources.md#the-gemini-provider): an invented answer citing three redirect
    // links, resolved to an allowed page (pinned), a host not allowed, and a private address (LINK_UNRESOLVED); the run
    // completes with the resolved URLs only and the search suggestions kept on each query sent.
    [Fact]
    public async Task A_search_run_through_gemini_stores_the_resolved_urls_filtered_by_the_allowlist()
    {
        var ct = TestContext.Current.CancellationToken;
        var caseId = await CaseAsync(ct);
        const string answer = """
            {"candidates":[{"content":{"parts":[{"text":"不使用"}]},"finishReason":"STOP","groundingMetadata":{
              "searchEntryPoint":{"renderedContent":"<div>建議</div>"},
              "groundingChunks":[{"web":{"uri":"https://vertexaisearch.cloud.google.com/grounding-api-redirect/1","title":"news.example.test"}},
                {"web":{"uri":"https://vertexaisearch.cloud.google.com/grounding-api-redirect/2","title":"blog.example.org"}},
                {"web":{"uri":"https://vertexaisearch.cloud.google.com/grounding-api-redirect/3","title":"intranet"}}],
              "groundingSupports":[{"segment":{"startIndex":0,"endIndex":2,"text":"起訴"},"groundingChunkIndices":[0]}]}}]}
            """;
        var web = new WebStub(u => u.Host == "gemini.example.test" ? (System.Net.HttpStatusCode.OK, "application/json", System.Text.Encoding.UTF8.GetBytes(answer))
            : u.AbsolutePath.EndsWith("/1", StringComparison.Ordinal) ? (System.Net.HttpStatusCode.Found, $"location:https://{Host}/s/1", [])
            : u.AbsolutePath.EndsWith("/2", StringComparison.Ordinal) ? (System.Net.HttpStatusCode.Found, "location:https://blog.example.org/x", [])
            : (System.Net.HttpStatusCode.Found, "location:http://10.0.0.7/x", []));
        var gemini = new Infra.Search.GeminiWebSearch(new HttpClient(web), new("test-key", "test-model", new Uri("https://gemini.example.test/")), WebStub.Dns(), _clock);
        var pages = Pages();
        var searches = Search(pages, gemini, Host);
        var run = (await searches.SubmitAsync(caseId, ct))!;

        var done = await RunUntilSettledAsync(Worker(pages, searches), run.SearchId, ct);

        Assert.Equal((SearchRunStatus.Completed, 2, "gemini"), (done.Status, done.Revision, done.Provider));
        Assert.Equal([("KEPT", "PINNED"), ("NOT_ALLOWED", null), ("LINK_UNRESOLVED", null), ("DUPLICATE_URL", null), ("NOT_ALLOWED", null), ("LINK_UNRESOLVED", null)],
            done.Results!.Select(Outcome));
        Assert.Equal([$"https://{Host}/s/1", "https://blog.example.org/x", null, $"https://{Host}/s/1", "https://blog.example.org/x", null], done.Results!.Select(r => r.Url));
        Assert.Equal("URL_NOT_ALLOWED", done.Results![2].Rule);
        Assert.Equal(["<div>建議</div>", "<div>建議</div>"], done.Queries!.Select(q => q.SearchSuggestions));
        // Two queries, each one API call and the three links resolved once a call.
        Assert.Equal(8, web.RequestedUrls.Count);
        Assert.Equal(2, web.RequestedUrls.Count(u => u.Host == "gemini.example.test"));
    }

    // The gate on the job's path: a page judged NOT_NEGATIVE and a page not read stay out of the Case; with no page pinned the
    // run completes with no revision.
    [Fact]
    public async Task A_run_whose_pages_are_judged_not_negative_or_not_read_completes_with_no_revision()
    {
        var ct = TestContext.Current.CancellationToken;
        var caseId = await CaseAsync(ct);
        _texts[$"https://{Host}/s/1"] = $"今日天氣晴朗，{Name}出席活動。";
        var pages = Pages(new FakeJudge());
        var searches = Search(pages, new FakeSearch(_ => Results($"https://{Host}/s/1", $"https://{Host}/s/2")), Host);
        var run = (await searches.SubmitAsync(caseId, ct))!;

        var done = await RunUntilSettledAsync(Worker(pages, searches), run.SearchId, ct);

        Assert.Equal((SearchRunStatus.Completed, (int?)null), (done.Status, done.Revision));
        Assert.Equal([("KEPT", "JUDGED_NOT_NEGATIVE"), ("KEPT", "PAGE_NOT_READ"), ("DUPLICATE_URL", null), ("DUPLICATE_URL", null)], done.Results!.Select(Outcome));
        Assert.Equal((PageTier.NotNegative, PageStatus.Refused), (done.Results![0].Tier, done.Results[1].PageStatus));
        Assert.Equal(1, (await _cases.GetAsync(caseId, ct))!.CurrentRevision);
    }

    // Every result refused by the allowlist: no page is fetched, and the run completes at once with no revision.
    [Fact]
    public async Task A_run_whose_results_are_all_refused_completes_at_once_fetching_nothing()
    {
        var ct = TestContext.Current.CancellationToken;
        var caseId = await CaseAsync(ct);
        var pages = Pages();
        var searches = Search(pages, new FakeSearch(_ => Results($"https://{Host}/s/1", "https://news.example.test:8443/s/3")));
        var run = (await searches.SubmitAsync(caseId, ct))!;

        Assert.Equal(1, await Worker(pages, searches).RunOnceAsync(ct));

        var done = (await _searches.GetAsync(run.SearchId, ct))!;
        Assert.Equal((SearchRunStatus.Completed, (int?)null), (done.Status, done.Revision));
        Assert.Equal(["NOT_ALLOWED", "URL_REFUSED", "NOT_ALLOWED", "URL_REFUSED"], done.Results!.Select(r => Outcome(r).Outcome));
        await using var c = await _db.OpenAsync(ct);
        Assert.Equal(0, await c.QuerySingleAsync<int>("SELECT COUNT(*) FROM job WHERE job_type = 'FETCH_PAGE'"));
    }

    // A dead-lettered job leaves its run FAILED with the job's code, never WAITING or QUEUED; a rerun runs it again to the end.
    [Fact]
    public async Task A_dead_lettered_search_job_fails_its_run_with_the_job_s_code_and_a_rerun_completes_it()
    {
        var ct = TestContext.Current.CancellationToken;
        var caseId = await CaseAsync(ct);
        var down = true;
        var provider = new FakeSearch(_ => down ? throw new HttpRequestException("provider down") : Results($"https://{Host}/s/1"));
        var pages = Pages();
        var searches = Search(pages, provider, Host);
        var run = (await searches.SubmitAsync(caseId, ct))!;
        var worker = Worker(pages, searches, maxAttempts: 1);

        Assert.Equal(1, await worker.RunOnceAsync(ct));
        var failed = (await _searches.GetAsync(run.SearchId, ct))!;
        Assert.Equal((SearchRunStatus.Failed, "EXCEPTION:HttpRequestException", T0), (failed.Status, failed.Problem, failed.CompletedAt));

        // The rerun puts a run never searched back to QUEUED with its job, the problem and completion cleared.
        down = false;
        Assert.Equal(1, await worker.RerunAsync(run.BatchId, ct));
        var requeued = (await _searches.GetAsync(run.SearchId, ct))!;
        Assert.Equal((SearchRunStatus.Queued, (string?)null, (DateTimeOffset?)null), (requeued.Status, requeued.Problem, requeued.CompletedAt));
        var done = await RunUntilSettledAsync(worker, run.SearchId, ct);
        Assert.Equal((SearchRunStatus.Completed, (string?)null, 2), (done.Status, done.Problem, done.Revision));
    }

    // A provider that refuses the request (WebSearchRejectedException) dead-letters the job on its first attempt, budget left,
    // and the run is FAILED with that code.
    [Fact]
    public async Task A_rejected_search_dead_letters_its_job_on_the_first_attempt_and_fails_the_run()
    {
        var ct = TestContext.Current.CancellationToken;
        var caseId = await CaseAsync(ct);
        var provider = new FakeSearch(_ => throw new WebSearchRejectedException("Gemini refused the request with 403."));
        var pages = Pages();
        var searches = Search(pages, provider, Host);
        var run = (await searches.SubmitAsync(caseId, ct))!;
        var worker = Worker(pages, searches, maxAttempts: 3);

        Assert.Equal(1, await worker.RunOnceAsync(ct));

        var failed = (await _searches.GetAsync(run.SearchId, ct))!;
        Assert.Equal((SearchRunStatus.Failed, "EXCEPTION:WebSearchRejectedException"), (failed.Status, failed.Problem));
        var job = Assert.Single((await worker.GetAsync(run.BatchId, ct))!.Items);
        Assert.Equal((JobStatus.DeadLetter, 1), (job.Status, job.AttemptCount));
        Assert.Single(provider.Queries);
    }

    // A provider that cannot answer now (WebSearchUnavailableException) is retried: the run completes on the second attempt.
    [Fact]
    public async Task An_unavailable_search_is_retried_and_the_run_completes_on_the_second_attempt()
    {
        var ct = TestContext.Current.CancellationToken;
        var caseId = await CaseAsync(ct);
        var calls = 0;
        var provider = new FakeSearch(_ => Interlocked.Increment(ref calls) == 1 ? throw new WebSearchUnavailableException("Gemini answered 503.") : Results($"https://{Host}/s/1"));
        var pages = Pages();
        var searches = Search(pages, provider, Host);
        var run = (await searches.SubmitAsync(caseId, ct))!;
        var worker = Worker(pages, searches, maxAttempts: 3);

        Assert.Equal(1, await worker.RunOnceAsync(ct));
        var retried = Assert.Single((await worker.GetAsync(run.BatchId, ct))!.Items);
        Assert.Equal((JobStatus.Pending, "EXCEPTION:WebSearchUnavailableException", 1), (retried.Status, retried.ErrorCode, retried.AttemptCount));
        Assert.Equal(SearchRunStatus.Queued, (await _searches.GetAsync(run.SearchId, ct))!.Status);

        var done = await RunUntilSettledAsync(worker, run.SearchId, ct);

        Assert.Equal((SearchRunStatus.Completed, 2, (string?)null), (done.Status, done.Revision, done.Problem));
        var job = Assert.Single((await worker.GetAsync(run.BatchId, ct))!.Items);
        Assert.Equal((JobStatus.Succeeded, 2), (job.Status, job.AttemptCount));
    }

    // A run that had searched before its job dead-lettered goes back to WAITING on the rerun, not FAILED, and completes.
    [Fact]
    public async Task A_rerun_puts_a_run_that_had_searched_back_to_waiting()
    {
        var ct = TestContext.Current.CancellationToken;
        var caseId = await CaseAsync(ct);
        var pages = Pages();
        await ReadAsync(pages, $"https://{Host}/s/1", ct);
        var reads = 0;
        var broken = Search(pages, new FakeSearch(_ => Results($"https://{Host}/s/1")), _cases,
            files => ++reads == 1 ? TxtCaseReader.ReadFiles(files) : throw new InvalidDataException("input unreadable"), Host);
        var run = (await broken.SubmitAsync(caseId, ct))!;

        Assert.Equal(2, await Worker(pages, broken, maxAttempts: 1).RunOnceAsync(ct)); // the search, and the fetch job of the page read by hand
        var failed = (await _searches.GetAsync(run.SearchId, ct))!;
        Assert.Equal((SearchRunStatus.Failed, "EXCEPTION:InvalidDataException", true), (failed.Status, failed.Problem, failed.SearchedAt is not null));

        var worker = Worker(pages, Search(pages, new FakeSearch(_ => Results($"https://{Host}/s/1")), Host), maxAttempts: 1);
        Assert.Equal(1, await worker.RerunAsync(run.BatchId, ct));
        var waiting = (await _searches.GetAsync(run.SearchId, ct))!;
        Assert.Equal((SearchRunStatus.Waiting, (string?)null, (DateTimeOffset?)null), (waiting.Status, waiting.Problem, waiting.CompletedAt));
        var done = await RunUntilSettledAsync(worker, run.SearchId, ct);
        Assert.Equal((SearchRunStatus.Completed, 2), (done.Status, done.Revision));
    }

    // A Case with no analysis yet (revision 0) gets no run.
    [Fact]
    public async Task A_case_at_revision_0_gets_no_search()
    {
        var ct = TestContext.Current.CancellationToken;
        await _cases.CreateAsync(new CaseRecord("case-r0", "s-r0", "e-r0", CaseStatus.Open, 0, null, T0, T0), ct);

        Assert.Null(await Search(Pages(), new FakeSearch(_ => []), Host).SubmitAsync("case-r0", ct));
        await using var c = await _db.OpenAsync(ct);
        Assert.Equal(0, await c.QuerySingleAsync<int>("SELECT COUNT(*) FROM search_run"));
    }

    // A missing stage answer before the last attempt defers the search job as STAGE_NO_ANSWER (retried, never dead-lettered
    // from here) and leaves its run WAITING.
    [Fact]
    public async Task A_missing_stage_answer_defers_the_search_job_as_STAGE_NO_ANSWER()
    {
        var ct = TestContext.Current.CancellationToken;
        var caseId = await CaseAsync(ct);
        var pages = Pages();
        await ReadAsync(pages, $"https://{Host}/s/1", ct);
        var reads = 0;
        var searches = Search(pages, new FakeSearch(_ => Results($"https://{Host}/s/1")), _cases,
            files => ++reads == 1 ? TxtCaseReader.ReadFiles(files) : throw new StageAnswerMissingException(), Host);
        var run = (await searches.SubmitAsync(caseId, ct))!;
        var worker = Worker(pages, searches);

        Assert.Equal(2, await worker.RunOnceAsync(ct)); // the search, and the fetch job of the page read by hand above

        var job = Assert.Single((await worker.GetAsync(run.BatchId, ct))!.Items);
        Assert.Equal((JobStatus.Pending, "STAGE_NO_ANSWER", 1), (job.Status, job.ErrorCode, job.AttemptCount));
        Assert.Equal(SearchRunStatus.Waiting, (await _searches.GetAsync(run.SearchId, ct))!.Status);
    }

    // A host without the search's services (the platform mode's bank host, or none composed) dead-letters the job at once,
    // and its run reads FAILED with that code.
    [Fact]
    public async Task A_search_job_on_a_host_without_a_provider_fails_its_run_as_JOB_NOT_ON_THIS_HOST()
    {
        var ct = TestContext.Current.CancellationToken;
        var caseId = await CaseAsync(ct);
        var pages = Pages();
        var run = (await Search(pages, new FakeSearch(_ => []), Host).SubmitAsync(caseId, ct))!;

        Assert.Equal(1, await Worker(pages, Search(pages, search: null, Host)).RunOnceAsync(ct));

        var failed = (await _searches.GetAsync(run.SearchId, ct))!;
        Assert.Equal((SearchRunStatus.Failed, "JOB_NOT_ON_THIS_HOST"), (failed.Status, failed.Problem));
    }

    // Two requests are two runs (pipeline-api-and-batch.md#idempotency): each its own random id and job; an unknown Case none.
    [Fact]
    public async Task Each_request_is_a_new_run_with_its_own_id_and_job()
    {
        var ct = TestContext.Current.CancellationToken;
        var caseId = await CaseAsync(ct);
        var searches = Search(Pages(), new FakeSearch(_ => []), Host);

        var first = (await searches.SubmitAsync(caseId, ct))!;
        var second = (await searches.SubmitAsync(caseId, ct))!;

        Assert.NotEqual(first.SearchId, second.SearchId);
        Assert.NotEqual(first.JobId, second.JobId);
        Assert.Null(await searches.SubmitAsync("no-such-case", ct));
        await using var c = await _db.OpenAsync(ct);
        Assert.Equal(2, await c.QuerySingleAsync<int>("SELECT COUNT(*) FROM job WHERE job_type = 'SEARCH_WEB'"));
    }

    // A page read within a day is reused: the search queues no fetch for it and completes on its first attempt.
    [Fact]
    public async Task A_page_read_within_a_day_is_reused_without_a_fetch()
    {
        var ct = TestContext.Current.CancellationToken;
        var caseId = await CaseAsync(ct);
        var pages = Pages();
        var url = $"https://{Host}/s/1";
        var (queued, _) = await pages.SubmitAsync(url, ct);
        await pages.FetchAsync(new PageJob(queued.PageId, url), queued.JobId!, lastAttempt: true, () => Task.CompletedTask, ct);
        _clock.Advance(TimeSpan.FromHours(23));
        var searches = Search(pages, new FakeSearch(_ => Results(url)), Host);
        var run = (await searches.SubmitAsync(caseId, ct))!;

        Assert.Equal(2, await Worker(pages, searches).RunOnceAsync(ct)); // the search, and the earlier fetch job run by hand above

        var done = (await _searches.GetAsync(run.SearchId, ct))!;
        Assert.Equal((SearchRunStatus.Completed, 2), (done.Status, done.Revision));
        await using var c = await _db.OpenAsync(ct);
        Assert.Equal(1, await c.QuerySingleAsync<int>("SELECT COUNT(*) FROM job WHERE job_type = 'FETCH_PAGE'"));
    }

    // The personal data boundary (system-overview.md#personal-data-boundary): the subject's name is in the queries sent to the
    // provider and in the run stored with the Case, and nowhere else: not in any column of a job or page row, a batch item, a
    // log line or a span tag. The page found does not name the subject, so every page column can be scanned. A provider that
    // fails with the query in its message leaves only the exception's type: EXCEPTION:<type>.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task The_name_reaches_only_the_provider_s_queries_and_the_stored_run(bool providerThrows)
    {
        var ct = TestContext.Current.CancellationToken;
        var tags = new List<string>();
        using var listener = new ActivityListener
        {
            ShouldListenTo = s => s.Name == AmlTelemetry.Name,
            Sample = (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.AllDataAndRecorded,
            ActivityStopped = a => { lock (tags) tags.AddRange(a.TagObjects.Select(t => $"{a.OperationName} {t.Key}={t.Value}")); },
        };
        ActivitySource.AddActivityListener(listener);
        _texts[$"https://{Host}/s/1"] = "〔本報記者／臺北報導〕被告王大明涉嫌詐欺，遭臺北地檢署提起公訴。";
        var caseId = await CaseAsync(ct);
        var provider = new FakeSearch(q => providerThrows ? throw new HttpRequestException($"provider refused {q}") : Results($"https://{Host}/s/1"));
        var pages = Pages();
        var searches = Search(pages, provider, Host);
        var warnings = new List<string>();
        var worker = Worker(pages, searches, maxAttempts: 1);
        worker.Warn = w => { lock (warnings) warnings.Add(w); };
        var run = (await searches.SubmitAsync(caseId, ct))!;

        var done = await RunUntilSettledAsync(worker, run.SearchId, ct);

        Assert.Equal(providerThrows ? (SearchRunStatus.Failed, "EXCEPTION:HttpRequestException") : (SearchRunStatus.Completed, null), (done.Status, done.Problem));
        Assert.NotEmpty(provider.Queries);
        Assert.All(provider.Queries, q => Assert.Contains(Name, q, StringComparison.Ordinal));
        await using var c = await _db.OpenAsync(ct);
        // Stored JSON writes the name escaped (\uXXXX): both spellings are looked for.
        var escaped = System.Text.Json.JsonSerializer.Serialize(Name, CaseJson.Options).Trim('"');
        var runJson = await c.QuerySingleAsync<string>("SELECT run_json FROM search_run WHERE search_id = @id", new { id = run.SearchId });
        Assert.Equal(!providerThrows, runJson.Contains(escaped, StringComparison.Ordinal));
        Assert.Equal($"{{\"searchId\":\"{run.SearchId}\"}}", await c.QuerySingleAsync<string>("SELECT payload FROM job WHERE job_id = @id", new { id = run.JobId }));
        var jobs = (await c.QueryAsync("SELECT * FROM job")).Cast<IDictionary<string, object>>().ToList();
        Assert.Contains(jobs, j => (string)j["error_code"] == (providerThrows ? "EXCEPTION:HttpRequestException" : null));
        var pageRows = (await c.QueryAsync("SELECT * FROM web_page")).Cast<IDictionary<string, object>>().ToList();
        Assert.Equal(providerThrows ? 0 : 1, pageRows.Count);
        var elsewhere = jobs.Concat(pageRows).SelectMany(r => r.Select(col => $"{col.Key}={col.Value}")).ToList();
        elsewhere.Add(System.Text.Json.JsonSerializer.Serialize((await worker.GetAsync(run.BatchId, ct))!.Items, CaseJson.Options));
        Assert.All(elsewhere.Concat(warnings).Concat(_observed.Select(o => o.ToString())), s =>
        {
            Assert.DoesNotContain(Name, s, StringComparison.Ordinal);
            Assert.DoesNotContain(escaped, s, StringComparison.OrdinalIgnoreCase);
        });
        Assert.Contains($"SearchWeb aml.search_id={run.SearchId}", tags);
        Assert.DoesNotContain(tags, t => t.Contains(Name, StringComparison.Ordinal));
    }

    // Redirects end where the allowlist says: a page on an allowed host whose final URL is off the list is PAGE_OFF_ALLOWLIST
    // and not pinned; a redirect within the list is pinned.
    [Fact]
    public async Task A_found_page_redirected_off_the_allowlist_is_not_pinned_and_one_redirected_within_it_is()
    {
        var ct = TestContext.Current.CancellationToken;
        var caseId = await CaseAsync(ct);
        _texts[$"https://{Host}/s/2"] = _texts[$"https://{Host}/s/1"];
        _redirects[$"https://{Host}/s/1"] = "https://blog.example.org/x";
        _redirects[$"https://{Host}/s/2"] = $"https://{Host}/moved";
        var pages = Pages();
        var searches = Search(pages, new FakeSearch(_ => Results($"https://{Host}/s/1", $"https://{Host}/s/2")), Host);
        var run = (await searches.SubmitAsync(caseId, ct))!;

        var done = await RunUntilSettledAsync(Worker(pages, searches), run.SearchId, ct);

        Assert.Equal((SearchRunStatus.Completed, 2), (done.Status, done.Revision));
        Assert.Equal([("KEPT", "PAGE_OFF_ALLOWLIST"), ("KEPT", "PINNED")], done.Results!.Take(2).Select(Outcome));
        var input = (await _cases.LatestInputAsync(caseId, ct))!;
        Assert.Equal([PageSnapshots.FoundFileName(done.Results![1].PageId!)], input.Keys.Where(PageSnapshots.IsFile));
    }

    // Read a page now, as its FETCH_PAGE job would, so a search finds it READ.
    private static async Task ReadAsync(PageService pages, string url, CancellationToken ct)
    {
        var (queued, _) = await pages.SubmitAsync(url, ct);
        await pages.FetchAsync(new PageJob(queued.PageId, url), queued.JobId!, lastAttempt: true, () => Task.CompletedTask, ct);
    }

    private static Task<(string CaseId, int? Revision)> RunAsync(SearchService searches, SearchRun run, CancellationToken ct, Func<Task>? beforeWrite = null) =>
        searches.RunAsync(new SearchJob(run.SearchId), beforeWrite ?? (() => Task.CompletedTask), lastAttempt: true, ct);

    // Two runs of one Case interleaved: A reads the Case and its input, B writes a revision with its found page, A writes. A's
    // write is refused (INPUT_SUPERSEDED: it read the Case first) and its rerun builds on B's input: both pages are pinned.
    [Fact]
    public async Task Two_runs_of_one_case_interleaved_both_pin_their_pages()
    {
        var ct = TestContext.Current.CancellationToken;
        var caseId = await CaseAsync(ct);
        _texts[$"https://{Host}/s/2"] = _texts[$"https://{Host}/s/1"];
        var pages = Pages();
        await ReadAsync(pages, $"https://{Host}/s/1", ct);
        await ReadAsync(pages, $"https://{Host}/s/2", ct);
        var a = Search(pages, new FakeSearch(_ => Results($"https://{Host}/s/1")), Host);
        var b = Search(pages, new FakeSearch(_ => Results($"https://{Host}/s/2")), Host);
        var runA = (await a.SubmitAsync(caseId, ct))!;
        var runB = (await b.SubmitAsync(caseId, ct))!;
        var interleaved = false;

        await Assert.ThrowsAsync<CaseInputSupersededException>(() => RunAsync(a, runA, ct, async () =>
        {
            if (interleaved) return;
            interleaved = true;
            Assert.Equal(2, (await RunAsync(b, runB, ct)).Revision);
        }));
        Assert.Equal(3, (await RunAsync(a, runA, ct)).Revision);

        var input = (await _cases.LatestInputAsync(caseId, ct))!;
        Assert.Equal(Enumerable.Range(1, 2).Select(i => PageSnapshots.FoundFileName(PageUrl.PageId($"https://{Host}/s/{i}"))).Order(StringComparer.Ordinal),
            input.Keys.Where(PageSnapshots.IsFile).Order(StringComparer.Ordinal));
    }

    // A list re-analysis's revision (a new Profile version) written BETWEEN the search's read of the Case and its read of the
    // input: the search's write is refused (INPUT_SUPERSEDED), and its retry writes a revision holding both changes.
    [Fact]
    public async Task A_revision_written_between_the_search_s_two_reads_is_kept_by_its_retry()
    {
        var ct = TestContext.Current.CancellationToken;
        const string id = "90000188";
        var files = ListSearchFiles.Case(Name, tableRows: [id]);
        files[ListSearchFiles.FileName(id)] = ListSearchFiles.Profile(id, [Name], []);
        var caseId = (await _caseService.CreateAsync("s-search", "e-search", TxtCaseReader.ReadFiles(files), ct, files)).CaseId;
        var changed = ListSearchFiles.Profile(id, [Name], [], dob: "1980/5");
        await _listService.ImportAsync(new Dictionary<string, string> { [ListSearchFiles.FileName(id)] = changed }, ct);
        var pages = Pages();
        await ReadAsync(pages, $"https://{Host}/s/1", ct);
        var store = new WriteBetweenTheReads(_cases);
        var searches = Search(pages, new FakeSearch(_ => Results($"https://{Host}/s/1")), store, TxtCaseReader.ReadFiles, Host);
        var run = (await searches.SubmitAsync(caseId, ct))!;
        store.Arm(async () => Assert.Equal(2, (await _listService.ReanalyzeWithLatestProfilesAsync(caseId, ct)).CurrentRevision));

        await Assert.ThrowsAsync<CaseInputSupersededException>(() => RunAsync(searches, run, ct));
        Assert.Equal(3, (await RunAsync(searches, run, ct)).Revision);

        var input = (await _cases.LatestInputAsync(caseId, ct))!;
        Assert.Equal((changed, true), (input[ListSearchFiles.FileName(id)], input.ContainsKey(PageSnapshots.FoundFileName(PageUrl.PageId($"https://{Host}/s/1")))));
    }

    // The wait ends Search:MaxWaitMinutes (60) after the search, on the injected clock: a second before, the job still waits;
    // at the limit the run completes with the page read so far pinned and the page still PENDING recorded PAGE_NOT_SETTLED.
    [Theory]
    [InlineData(-1, false)]
    [InlineData(0, true)]
    public async Task A_run_waits_for_its_pages_until_MaxWait_after_its_search(int secondsFromLimit, bool completes)
    {
        var ct = TestContext.Current.CancellationToken;
        var caseId = await CaseAsync(ct);
        _texts[$"https://{Host}/s/2"] = _texts[$"https://{Host}/s/1"];
        var pages = Pages();
        await ReadAsync(pages, $"https://{Host}/s/1", ct);
        var searches = Search(pages, new FakeSearch(_ => Results($"https://{Host}/s/1", $"https://{Host}/s/2")), Host);
        var run = (await searches.SubmitAsync(caseId, ct))!;
        await Assert.ThrowsAsync<SearchPagesPendingException>(() => RunAsync(searches, run, ct));

        _clock.Advance(TimeSpan.FromMinutes(60) + TimeSpan.FromSeconds(secondsFromLimit));

        if (!completes)
        {
            await Assert.ThrowsAsync<SearchPagesPendingException>(() => RunAsync(searches, run, ct));
            Assert.Equal(SearchRunStatus.Waiting, (await _searches.GetAsync(run.SearchId, ct))!.Status);
            return;
        }
        Assert.Equal(2, (await RunAsync(searches, run, ct)).Revision);
        var done = (await _searches.GetAsync(run.SearchId, ct))!;
        Assert.Equal([("KEPT", "PINNED"), ("KEPT", "PAGE_NOT_SETTLED")], done.Results!.Take(2).Select(Outcome));
        Assert.Equal((SearchRunStatus.Completed, PageStatus.Pending), (done.Status, done.Results![1].PageStatus));
        var input = (await _cases.LatestInputAsync(caseId, ct))!;
        Assert.DoesNotContain(PageSnapshots.FoundFileName(done.Results[1].PageId!), input.Keys);
    }

    // A run's revision is the one it wrote, or none: not a retry's after its revision was written (the pages are in the input
    // already), and not another run's that pinned the same page.
    [Fact]
    public async Task A_run_records_only_the_revision_it_wrote_itself()
    {
        var ct = TestContext.Current.CancellationToken;
        var caseId = await CaseAsync(ct);
        var pages = Pages();
        await ReadAsync(pages, $"https://{Host}/s/1", ct);
        var searches = Search(pages, new FakeSearch(_ => Results($"https://{Host}/s/1")), Host);
        var first = (await searches.SubmitAsync(caseId, ct))!;
        Assert.Equal(2, (await RunAsync(searches, first, ct)).Revision);

        // The attempt that wrote revision 2 stopped before recording COMPLETED: its retry writes nothing and records none.
        await _searches.SaveAsync((await _searches.GetAsync(first.SearchId, ct))! with { Status = SearchRunStatus.Waiting, Revision = null, CompletedAt = null }, ct);
        Assert.Null((await RunAsync(searches, first, ct)).Revision);
        var second = (await searches.SubmitAsync(caseId, ct))!;
        Assert.Null((await RunAsync(searches, second, ct)).Revision);

        Assert.Equal((SearchRunStatus.Completed, (int?)null), ((await _searches.GetAsync(first.SearchId, ct))!.Status, (await _searches.GetAsync(first.SearchId, ct))!.Revision));
        Assert.Equal(("PINNED", (int?)null), (Outcome((await _searches.GetAsync(second.SearchId, ct))!.Results![0]).Use, (await _searches.GetAsync(second.SearchId, ct))!.Revision));
        Assert.Equal(2, (await _cases.GetAsync(caseId, ct))!.CurrentRevision);
    }
}

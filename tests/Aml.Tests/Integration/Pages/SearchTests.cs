using Aml.Core.Cases;
using Aml.Core.Cases.State;
using Aml.Core.PartiesAndLists.Retrieval;
using Aml.Core.PublicTextReading.Pages;
using Aml.Core.Search;
using Aml.Infra.Cases.Txt;
using Aml.Infra.PublicTextReading.Persistence;
using Aml.Infra.Search;
using Aml.Services.Cases;
using Aml.Services.Host;
using Aml.Services.Jobs;
using Aml.Services.Ports;
using Aml.Services.PublicTextReading;
using Aml.Services.Search;
using Dapper;

namespace Aml.Tests.Integration.Pages;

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

        public Task<WebSearchAnswer> SearchAsync(string query, int count, CancellationToken ct)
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
    private LocalPages Pages(IPageJudge? judge = null) =>
        new(_pageStore, (url, _) => Task.FromResult(_texts.TryGetValue(url.AbsoluteUri, out var text)
            ? new PageFetch(_redirects.GetValueOrDefault(url.AbsoluteUri, url.AbsoluteUri), "text/html", PageSnapshots.TextHash(text), "標題", text)
            : new PageFetch(url.AbsoluteUri, "text/html", null, null, null, PageProblems.RobotsDisallowed)), _clock, pageJudge: judge);

    private CaseSearchJob Search(LocalPages pages, IWebSearch? search, params string[] allowed) => Search(pages, search, _cases, TxtCaseReader.ReadFiles, allowed);

    private CaseSearchJob Search(LocalPages pages, IWebSearch? search, ICaseStore cases, Func<IReadOnlyDictionary<string, string>, CaseInput> readCase, params string[] allowed) =>
        Job(new SearchService(_searches, pages, new SearchOptions { PageWait = TimeSpan.Zero, AllowedHosts = allowed }, _clock, search,
            (id, status, sent, kept) => { lock (_observed) _observed.Add((id, status, sent, kept)); }), cases, readCase);

    private CaseSearchJob Job(SearchService searches, ICaseStore? cases = null, Func<IReadOnlyDictionary<string, string>, CaseInput>? readCase = null) =>
        new(searches, cases ?? _cases, _caseService, readCase ?? TxtCaseReader.ReadFiles);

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
    }

    private BatchService Worker(LocalPages pages, CaseSearchJob searches, int maxAttempts = 3) =>
        new(_jobs, new BatchOptions { MaxAttempts = maxAttempts, RetryDelay = TimeSpan.Zero }, _clock, new CaseAnalysisJob(_caseService, TxtCaseReader.ReadFiles), pages.Fetcher, searches);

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

    private static (string Outcome, string? Use) Outcome(SearchResult r) => (Aml.Core.SharedKernel.EnumCodes.Code(r.Outcome), r.Use is { } u ? Aml.Core.SharedKernel.EnumCodes.Code(u) : null);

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
        // The page was submitted transient and released once the revision held it: no page row and no fetch job are left.
        await using (var c = await _db.OpenAsync(ct))
            Assert.Equal((0, 0), (await c.QuerySingleAsync<int>("SELECT COUNT(*) FROM web_page"), await c.QuerySingleAsync<int>("SELECT COUNT(*) FROM job WHERE job_type = 'FETCH_PAGE'")));
        // Each change of state told to the host's log: queued, waiting (2 queries sent, 1 page kept), completed.
        Assert.Equal([(run.SearchId, SearchRunStatus.Queued, 0, 0), (run.SearchId, SearchRunStatus.Waiting, 2, 1), (run.SearchId, SearchRunStatus.Completed, 2, 1)], _observed);
    }

    /// <summary>The pages of <paramref name="inner"/>, recording each submit's URLs.</summary>
    private sealed class SubmitsRecorded(IReceivedPages inner) : IReceivedPages
    {
        public List<(IReadOnlyList<string> Urls, bool Transient)> Submits { get; } = [];
        public Task<IReadOnlyList<PageReceipt>> SubmitAsync(IReadOnlyList<string> canonicalUrls, bool transient, CancellationToken ct)
        {
            Submits.Add((canonicalUrls, transient));
            return inner.SubmitAsync(canonicalUrls, transient, ct);
        }
        public Task<PageRecord?> GetAsync(string pageId, CancellationToken ct) => inner.GetAsync(pageId, ct);
        public IAsyncEnumerable<SettledPage> GetAllAsync(IReadOnlyList<string> pageIds, TimeSpan wait, CancellationToken ct) => inner.GetAllAsync(pageIds, wait, ct);
        public Task ReleaseAsync(IReadOnlyList<string> pageIds, CancellationToken ct) => inner.ReleaseAsync(pageIds, ct);
    }

    // The kept pages of one search are submitted in one call (one readUrls request in the split), transient, in the results'
    // order; a result not kept is not submitted.
    [Fact]
    public async Task The_kept_pages_of_a_search_are_submitted_in_one_call()
    {
        var ct = TestContext.Current.CancellationToken;
        var caseId = await CaseAsync(ct);
        var pages = Pages();
        var recorded = new SubmitsRecorded(pages);
        var searches = Job(new SearchService(_searches, recorded, new SearchOptions { PageWait = TimeSpan.Zero, AllowedHosts = [Host] }, _clock,
            new FakeSearch(_ => Results($"https://{Host}/s/1", "https://blog.example.org/x", $"https://{Host}/s/2", $"https://{Host}/s/3"))));
        var run = (await searches.SubmitAsync(caseId, ct))!;

        Assert.Equal(1, await Worker(pages, searches).RunOnceAsync(ct));

        // (The pages gone since are submitted again in a second call: here none, which asks nothing.)
        var (urls, transient) = Assert.Single(recorded.Submits, s => s.Urls.Count > 0);
        Assert.Equal([$"https://{Host}/s/1", $"https://{Host}/s/2", $"https://{Host}/s/3"], urls);
        Assert.True(transient);
        var waiting = (await _searches.GetAsync(run.SearchId, ct))!;
        Assert.Equal([PageStatus.Pending, null, PageStatus.Pending, PageStatus.Pending], waiting.Results!.Take(4).Select(r => r.PageStatus));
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
        var gemini = new Infra.Search.GeminiWebSearch(new HttpClient(web), new("test-key", "test-model", new Uri("https://gemini.example.test/"), TimeSpan.FromSeconds(10)), WebStub.Dns(), _clock);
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

    // Each failure of the search call, in either mode (the provider's own, or the platform's searchWeb client), under 3 attempts:
    // unavailable is retried and the run completes once it answers, or fails with the job's code when it never does (the
    // platform without a provider answers 501, unavailable); a refusal of the query or of the request, and a provider refusing
    // this host, dead-letter the job on its first attempt, budget left, and the run is FAILED with that code.
    [Theory]
    [InlineData("WebSearchUnavailable", 1, "PENDING", "EXCEPTION:WebSearchUnavailableException", "COMPLETED", null, "SUCCEEDED", 2)]
    [InlineData("PlatformUnavailable", 1, "PENDING", "PLATFORM_UNAVAILABLE", "COMPLETED", null, "SUCCEEDED", 2)]
    [InlineData("PlatformUnavailable", 3, "PENDING", "PLATFORM_UNAVAILABLE", "FAILED", "PLATFORM_UNAVAILABLE", "DEAD_LETTER", 3)]
    [InlineData("WebSearchRejected", 3, "DEAD_LETTER", "EXCEPTION:WebSearchRejectedException", "FAILED", "EXCEPTION:WebSearchRejectedException", "DEAD_LETTER", 1)]
    [InlineData("PlatformRequestRejected", 3, "DEAD_LETTER", "EXCEPTION:PlatformRequestRejectedException", "FAILED", "EXCEPTION:PlatformRequestRejectedException", "DEAD_LETTER", 1)]
    [InlineData("WebSearchProviderFault", 3, "DEAD_LETTER", "SEARCH_PROVIDER_FAULT", "FAILED", "SEARCH_PROVIDER_FAULT", "DEAD_LETTER", 1)]
    public async Task A_failed_search_call_is_retried_or_dead_lettered_by_its_kind(string failure, int failedCalls, string firstJob, string firstCode,
        string runStatus, string? runProblem, string lastJob, int attempts)
    {
        var ct = TestContext.Current.CancellationToken;
        var caseId = await CaseAsync(ct);
        var calls = 0;
        Exception Thrown() => failure switch
        {
            "WebSearchUnavailable" => new WebSearchUnavailableException("Gemini answered 503."),
            "PlatformUnavailable" => new Aml.Core.SharedKernel.PlatformUnavailableException("The platform answered 501."),
            "WebSearchRejected" => new WebSearchRejectedException("Gemini refused the query with 400."),
            "PlatformRequestRejected" => new Aml.Core.SharedKernel.PlatformRequestRejectedException("The platform refused the request with 400."),
            _ => new WebSearchProviderFaultException("Gemini refused this host's request with 403."),
        };
        var provider = new FakeSearch(_ => Interlocked.Increment(ref calls) <= failedCalls ? throw Thrown() : Results($"https://{Host}/s/1"));
        var pages = Pages();
        var searches = Search(pages, provider, Host);
        var run = (await searches.SubmitAsync(caseId, ct))!;
        var worker = Worker(pages, searches, maxAttempts: 3);

        Assert.Equal(1, await worker.RunOnceAsync(ct));
        var first = Assert.Single((await worker.GetAsync(run.BatchId, ct))!.Items);
        Assert.Equal((firstJob, firstCode, 1), (Aml.Core.SharedKernel.EnumCodes.Code(first.Status), first.ErrorCode, first.AttemptCount));

        var done = await RunUntilSettledAsync(worker, run.SearchId, ct);

        Assert.Equal((runStatus, runProblem), (Aml.Core.SharedKernel.EnumCodes.Code(done.Status), done.Problem));
        var job = Assert.Single((await worker.GetAsync(run.BatchId, ct))!.Items);
        Assert.Equal((lastJob, attempts), (Aml.Core.SharedKernel.EnumCodes.Code(job.Status), job.AttemptCount));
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

    // Two requests are two runs (pipeline-api-and-batch.md#idempotency-and-late-results): each its own random id and job; an unknown Case none.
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
        var queued = await pages.SubmittedPageAsync(url, transient: false, ct);
        await pages.FetchAsync(new PageJob(queued.PageId, url), (await pages.StoredAsync(queued.PageId, ct)).JobId!, lastAttempt: true, () => Task.CompletedTask, ct);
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
        using var activities = new StoppedActivities(AmlTelemetry.Name);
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
        var escaped = System.Text.Json.JsonSerializer.Serialize(Name, AmlJson.Options).Trim('"');
        var runJson = await c.QuerySingleAsync<string>("SELECT run_json FROM search_run WHERE search_id = @id", new { id = run.SearchId });
        Assert.Equal(!providerThrows, runJson.Contains(escaped, StringComparison.Ordinal));
        Assert.Equal($"{{\"searchId\":\"{run.SearchId}\"}}", await c.QuerySingleAsync<string>("SELECT payload FROM job WHERE job_id = @id", new { id = run.JobId }));
        var jobs = (await c.QueryAsync("SELECT * FROM job")).Cast<IDictionary<string, object>>().ToList();
        Assert.Contains(jobs, j => (string)j["error_code"] == (providerThrows ? "EXCEPTION:HttpRequestException" : null));
        // The page the run kept was released at its end, with its fetch job: no page row is left to scan.
        var pageRows = (await c.QueryAsync("SELECT * FROM web_page")).Cast<IDictionary<string, object>>().ToList();
        Assert.Empty(pageRows);
        var elsewhere = jobs.Concat(pageRows).SelectMany(r => r.Select(col => $"{col.Key}={col.Value}")).ToList();
        elsewhere.Add(System.Text.Json.JsonSerializer.Serialize((await worker.GetAsync(run.BatchId, ct))!.Items, AmlJson.Options));
        Assert.All(elsewhere.Concat(warnings).Concat(_observed.Select(o => o.ToString())), s =>
        {
            Assert.DoesNotContain(Name, s, StringComparison.Ordinal);
            Assert.DoesNotContain(escaped, s, StringComparison.OrdinalIgnoreCase);
        });
        var seen = activities.Seen.SelectMany(a => a.TagObjects.Select(t => $"{a.OperationName} {t.Key}={t.Value}")).ToList();
        Assert.Contains($"SearchWeb aml.search_id={run.SearchId}", seen);
        Assert.DoesNotContain(seen, t => t.Contains(Name, StringComparison.Ordinal));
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

    // Read a page now, as its FETCH_PAGE job would, so a search finds it READ: received by URL, so kept.
    private static async Task ReadAsync(LocalPages pages, string url, CancellationToken ct)
    {
        var queued = await pages.SubmittedPageAsync(url, transient: false, ct);
        await pages.FetchAsync(new PageJob(queued.PageId, url), (await pages.StoredAsync(queued.PageId, ct)).JobId!, lastAttempt: true, () => Task.CompletedTask, ct);
    }

    private static Task<(string CaseId, int? Revision)> RunAsync(CaseSearchJob searches, SearchRun run, CancellationToken ct, Func<Task>? beforeWrite = null) =>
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

    // A re-analysis on request (POST …/analyses with a changed Profile file) written BETWEEN the search's read of the Case and
    // its read of the input: the search's write is refused (INPUT_SUPERSEDED), and its retry writes a revision holding both changes.
    [Fact]
    public async Task A_revision_written_between_the_search_s_two_reads_is_kept_by_its_retry()
    {
        var ct = TestContext.Current.CancellationToken;
        var (caseId, changed, searches, run) = await SearchWithRevisionBetweenTheReadsAsync(ct);

        await Assert.ThrowsAsync<CaseInputSupersededException>(() => RunAsync(searches, run, ct));
        Assert.Equal(3, (await RunAsync(searches, run, ct)).Revision);

        var input = (await _cases.LatestInputAsync(caseId, ct))!;
        Assert.Equal((changed[ChangedProfile], true), (input[ChangedProfile], input.ContainsKey(PageSnapshots.FoundFileName(PageUrl.PageId($"https://{Host}/s/1")))));
    }

    // On its last attempt a SEARCH_WEB job overtaken by a newer revision is deferred with the attempt given back, not
    // dead-lettered; its next run writes on the newest input.
    [Fact]
    public async Task A_superseded_search_job_on_its_last_attempt_is_deferred_and_later_completes_on_the_newest_input()
    {
        var ct = TestContext.Current.CancellationToken;
        var (caseId, changed, searches, run) = await SearchWithRevisionBetweenTheReadsAsync(ct);
        var worker = Worker(Pages(), searches, maxAttempts: 1);

        await worker.RunOnceAsync(ct);
        var deferred = Assert.Single((await worker.GetAsync(run.BatchId, ct))!.Items);
        Assert.Equal((JobStatus.Pending, CasePageReanalysis.InputSuperseded, 0, (int?)null),
            (deferred.Status, deferred.ErrorCode, deferred.AttemptCount, deferred.AnalysisRevision));

        await worker.RunOnceAsync(ct);
        var done = Assert.Single((await worker.GetAsync(run.BatchId, ct))!.Items);
        var input = (await _cases.LatestInputAsync(caseId, ct))!;
        Assert.Equal((JobStatus.Succeeded, 1, (int?)3, changed[ChangedProfile], true),
            (done.Status, done.AttemptCount, done.AnalysisRevision, input[ChangedProfile], input.ContainsKey(PageSnapshots.FoundFileName(PageUrl.PageId($"https://{Host}/s/1")))));
    }

    private static readonly string ChangedProfile = ListSearchFiles.FileName("90000188");

    // A Case on Profile 90000188 with a queued search finding one READ page; once armed, the Case store writes revision 2 (the
    // Profile file changed, sent on request) right after the search's first read of the Case or its input.
    private async Task<(string CaseId, Dictionary<string, string> Changed, CaseSearchJob Searches, SearchRun Run)> SearchWithRevisionBetweenTheReadsAsync(CancellationToken ct)
    {
        const string id = "90000188";
        var files = ListSearchFiles.Case(Name, tableRows: [id]);
        files[ChangedProfile] = ListSearchFiles.Profile(id, [Name], []);
        var caseId = (await _caseService.CreateAsync("s-search", "e-search", TxtCaseReader.ReadFiles(files), ct, files)).CaseId;
        var changed = new Dictionary<string, string>(files) { [ChangedProfile] = ListSearchFiles.Profile(id, [Name], [], dob: "1980/5") };
        var pages = Pages();
        await ReadAsync(pages, $"https://{Host}/s/1", ct);
        var store = new WriteBetweenTheReads(_cases);
        var searches = Search(pages, new FakeSearch(_ => Results($"https://{Host}/s/1")), store, TxtCaseReader.ReadFiles, Host);
        var run = (await searches.SubmitAsync(caseId, ct))!;
        store.Arm(async () => Assert.Equal(2, (await _caseService.ReanalyzeAsync(caseId, TxtCaseReader.ReadFiles(changed), ct, changed))!.CurrentRevision));
        return (caseId, changed, searches, run);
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
        await Assert.ThrowsAsync<PagesPendingException>(() => RunAsync(searches, run, ct));

        _clock.Advance(TimeSpan.FromMinutes(60) + TimeSpan.FromSeconds(secondsFromLimit));

        if (!completes)
        {
            await Assert.ThrowsAsync<PagesPendingException>(() => RunAsync(searches, run, ct));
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

    // A run's revision is the one it wrote, or none: a retry after its revision was written finds its found file naming it and
    // records that revision, past a later re-analysis of the same input; another run pinning the same page as it is records none.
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
        var stored = (await _cases.LatestInputAsync(caseId, ct))!;
        Assert.Equal(3, (await _caseService.ReanalyzeAsync(caseId, TxtCaseReader.ReadFiles(stored), ct, stored))!.CurrentRevision);

        // The attempt that wrote revision 2 stopped before recording COMPLETED: its retry writes nothing and records revision 2.
        await _searches.SaveAsync((await _searches.GetAsync(first.SearchId, ct))! with { Status = SearchRunStatus.Waiting, Revision = null, CompletedAt = null }, ct);
        Assert.Equal(2, (await RunAsync(searches, first, ct)).Revision);
        var second = (await searches.SubmitAsync(caseId, ct))!;
        Assert.Null((await RunAsync(searches, second, ct)).Revision);

        Assert.Equal((SearchRunStatus.Completed, (int?)2), ((await _searches.GetAsync(first.SearchId, ct))!.Status, (await _searches.GetAsync(first.SearchId, ct))!.Revision));
        Assert.Equal(("PINNED", (int?)null), (Outcome((await _searches.GetAsync(second.SearchId, ct))!.Results![0]).Use, (await _searches.GetAsync(second.SearchId, ct))!.Revision));
        Assert.Equal(3, (await _cases.GetAsync(caseId, ct))!.CurrentRevision);
        Assert.Equal(first.SearchId, PageSnapshots.SearchId((await _cases.LatestInputAsync(caseId, ct))![PageSnapshots.FoundFileName(PageUrl.PageId($"https://{Host}/s/1"))]));
    }

    // The job fails after its revision is written and before its run is saved COMPLETED; the retry, its page as it was or its
    // record changed since, writes no second revision: one revision in all, named by the run and by the job.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_search_job_failing_between_its_revision_and_its_run_writes_one_revision(bool pageChanged)
    {
        var ct = TestContext.Current.CancellationToken;
        var caseId = await CaseAsync(ct);
        var pages = Pages();
        var url = $"https://{Host}/s/1";
        await ReadAsync(pages, url, ct);
        var store = new CompletionFailsOnce(_searches);
        var searches = Job(new SearchService(store, pages, new SearchOptions { PageWait = TimeSpan.Zero, AllowedHosts = [Host] }, _clock, new FakeSearch(_ => Results(url))));
        var run = (await searches.SubmitAsync(caseId, ct))!;
        var worker = Worker(pages, searches);

        await worker.RunOnceAsync(ct);
        Assert.Equal((2, SearchRunStatus.Waiting), ((await _cases.GetAsync(caseId, ct))!.CurrentRevision, (await _searches.GetAsync(run.SearchId, ct))!.Status));
        if (pageChanged)
        {
            await using var c = await _db.OpenAsync(ct);
            Assert.Equal(1, await c.ExecuteAsync("UPDATE web_page SET title = '另一標題' WHERE page_id = @pageId", new { pageId = PageUrl.PageId(url) }));
        }
        var done = await RunUntilSettledAsync(worker, run.SearchId, ct);

        var job = Assert.Single((await worker.GetAsync(run.BatchId, ct))!.Items);
        Assert.Equal((SearchRunStatus.Completed, (int?)2, 2, JobStatus.Succeeded, (int?)2),
            (done.Status, done.Revision, (await _cases.GetAsync(caseId, ct))!.CurrentRevision, job.Status, job.AnalysisRevision));
    }

    // A found file stored before the files named their run is never taken for this run's: its retry, the page held as it is,
    // writes nothing and records no revision.
    [Fact]
    public async Task A_found_file_naming_no_run_is_not_taken_for_the_retry_s_own()
    {
        var ct = TestContext.Current.CancellationToken;
        var caseId = await CaseAsync(ct);
        var pages = Pages();
        await ReadAsync(pages, $"https://{Host}/s/1", ct);
        var searches = Search(pages, new FakeSearch(_ => Results($"https://{Host}/s/1")), Host);
        Assert.Equal(2, (await RunAsync(searches, (await searches.SubmitAsync(caseId, ct))!, ct)).Revision);
        var name = PageSnapshots.FoundFileName(PageUrl.PageId($"https://{Host}/s/1"));
        var stored = new Dictionary<string, string>((await _cases.LatestInputAsync(caseId, ct))!);
        stored[name] = PageSnapshots.Write(PageSnapshots.Read(stored[name]));
        Assert.Equal(3, (await _caseService.ReanalyzeAsync(caseId, TxtCaseReader.ReadFiles(stored), ct, stored))!.CurrentRevision);
        var run = (await searches.SubmitAsync(caseId, ct))!;
        Assert.Null((await RunAsync(searches, run, ct)).Revision);

        await StoppedBeforeCompletionAsync(run, ct);
        Assert.Null((await RunAsync(searches, run, ct)).Revision);

        Assert.Equal((SearchRunStatus.Completed, (int?)null, 3), ((await _searches.GetAsync(run.SearchId, ct))!.Status, (await _searches.GetAsync(run.SearchId, ct))!.Revision,
            (await _cases.GetAsync(caseId, ct))!.CurrentRevision));
        Assert.Null(PageSnapshots.SearchId((await _cases.LatestInputAsync(caseId, ct))![name]));
    }

    // The attempt that wrote a run's revision stopped before recording COMPLETED.
    private async Task StoppedBeforeCompletionAsync(SearchRun run, CancellationToken ct) =>
        await _searches.SaveAsync((await _searches.GetAsync(run.SearchId, ct))! with { Status = SearchRunStatus.Waiting, Revision = null, CompletedAt = null }, ct);

    // A re-analysis on request whose files leave out the found pages: the input replaced, the search's files gone from it.
    private async Task<int> ReanalyseWithoutFoundFilesAsync(CaseService analyses, string caseId, CancellationToken ct)
    {
        var files = (await _cases.LatestInputAsync(caseId, ct))!.Where(f => !PageSnapshots.IsFound(f.Key)).ToDictionary();
        return (await analyses.ReanalyzeAsync(caseId, TxtCaseReader.ReadFiles(files), ct, files))!.CurrentRevision;
    }

    // Two inputs on request between a run's attempts, neither holding its found file: the retry finds the revision it wrote
    // (2) and writes nothing, so the Case keeps its 4 revisions.
    [Fact]
    public async Task A_retry_past_two_replaced_inputs_records_the_revision_it_wrote()
    {
        var ct = TestContext.Current.CancellationToken;
        var caseId = await CaseAsync(ct);
        var pages = Pages();
        await ReadAsync(pages, $"https://{Host}/s/1", ct);
        var searches = Search(pages, new FakeSearch(_ => Results($"https://{Host}/s/1")), Host);
        var run = (await searches.SubmitAsync(caseId, ct))!;
        Assert.Equal(2, (await RunAsync(searches, run, ct)).Revision);
        await StoppedBeforeCompletionAsync(run, ct);
        Assert.Equal(3, await ReanalyseWithoutFoundFilesAsync(_caseService, caseId, ct));
        Assert.Equal(4, await ReanalyseWithoutFoundFilesAsync(_caseService, caseId, ct));

        Assert.Equal(2, (await RunAsync(searches, run, ct)).Revision);

        Assert.Equal((SearchRunStatus.Completed, (int?)2, 4), ((await _searches.GetAsync(run.SearchId, ct))!.Status, (await _searches.GetAsync(run.SearchId, ct))!.Revision,
            (await _cases.GetAsync(caseId, ct))!.CurrentRevision));
    }

    // The first write after the run's intent is saved fails: the Case write the intent announced.
    private Func<Task> FailsAfterIntent(SearchRun run, CancellationToken ct)
    {
        var failed = false;
        return async () =>
        {
            if (failed || await _searches.GetIntentAsync(run.SearchId, ct) is null) return;
            failed = true;
            throw new IOException("disk");
        };
    }

    // The page's record changed, as a page read again has.
    private async Task ChangePageAsync(string url, CancellationToken ct)
    {
        await using var c = await _db.OpenAsync(ct);
        Assert.Equal(1, await c.ExecuteAsync("UPDATE web_page SET title = '另一標題' WHERE page_id = @pageId", new { pageId = PageUrl.PageId(url) }));
    }

    // A's intent announced a write that failed; B then wrote revision 2 holding a file of the same name, naming B. A's retry
    // does not take it for its own: it finds the page held as it is by B's file and writes nothing, recording no revision.
    [Fact]
    public async Task Another_run_s_file_of_the_same_name_is_not_taken_for_the_retry_s_own()
    {
        var ct = TestContext.Current.CancellationToken;
        var caseId = await CaseAsync(ct);
        var pages = Pages();
        await ReadAsync(pages, $"https://{Host}/s/1", ct);
        var searches = Search(pages, new FakeSearch(_ => Results($"https://{Host}/s/1")), Host);
        var a = (await searches.SubmitAsync(caseId, ct))!;
        await Assert.ThrowsAsync<IOException>(() => RunAsync(searches, a, ct, FailsAfterIntent(a, ct)));
        var b = (await searches.SubmitAsync(caseId, ct))!;
        Assert.Equal(2, (await RunAsync(searches, b, ct)).Revision);

        Assert.Null((await RunAsync(searches, a, ct)).Revision);

        Assert.Equal(((int?)null, (int?)2, 2), ((await _searches.GetAsync(a.SearchId, ct))!.Revision, (await _searches.GetAsync(b.SearchId, ct))!.Revision,
            (await _cases.GetAsync(caseId, ct))!.CurrentRevision));
    }

    // The input replaced between the attempts and the page read again since (its record changed): the retry still finds the
    // revision its intent announced, records 2 and writes nothing.
    [Fact]
    public async Task A_retry_past_a_replaced_input_with_its_page_changed_records_the_revision_it_wrote()
    {
        var ct = TestContext.Current.CancellationToken;
        var caseId = await CaseAsync(ct);
        var pages = Pages();
        var url = $"https://{Host}/s/1";
        await ReadAsync(pages, url, ct);
        var searches = Search(pages, new FakeSearch(_ => Results(url)), Host);
        var run = (await searches.SubmitAsync(caseId, ct))!;
        Assert.Equal(2, (await RunAsync(searches, run, ct)).Revision);
        await StoppedBeforeCompletionAsync(run, ct);
        Assert.Equal(3, await ReanalyseWithoutFoundFilesAsync(_caseService, caseId, ct));
        await ChangePageAsync(url, ct);

        Assert.Equal(2, (await RunAsync(searches, run, ct)).Revision);

        Assert.Equal(3, (await _cases.GetAsync(caseId, ct))!.CurrentRevision);
    }

    // The intent saved, the Case write it announced failed: no revision holds its files, so the retry writes, once.
    [Fact]
    public async Task A_retry_after_its_announced_write_failed_writes_one_revision()
    {
        var ct = TestContext.Current.CancellationToken;
        var caseId = await CaseAsync(ct);
        var pages = Pages();
        await ReadAsync(pages, $"https://{Host}/s/1", ct);
        var searches = Search(pages, new FakeSearch(_ => Results($"https://{Host}/s/1")), Host);
        var run = (await searches.SubmitAsync(caseId, ct))!;
        await Assert.ThrowsAsync<IOException>(() => RunAsync(searches, run, ct, FailsAfterIntent(run, ct)));
        Assert.Equal(1, (await _cases.GetAsync(caseId, ct))!.CurrentRevision);

        Assert.Equal(2, (await RunAsync(searches, run, ct)).Revision);

        Assert.Equal(((int?)2, 2, 1), ((await _searches.GetAsync(run.SearchId, ct))!.Revision, (await _cases.GetAsync(caseId, ct))!.CurrentRevision,
            (await _searches.GetIntentAsync(run.SearchId, ct))!.BasisRevision));
    }

    // Dead-lettered after its write (its completion failed on its only attempt), then the input replaced and the page read
    // again: the operator's rerun keeps the intent and completes with revision 2, writing nothing.
    [Fact]
    public async Task A_rerun_from_dead_letter_after_its_write_records_that_revision()
    {
        var ct = TestContext.Current.CancellationToken;
        var caseId = await CaseAsync(ct);
        var pages = Pages();
        var url = $"https://{Host}/s/1";
        await ReadAsync(pages, url, ct);
        var searches = Job(new SearchService(new CompletionFailsOnce(_searches), pages, new SearchOptions { PageWait = TimeSpan.Zero, AllowedHosts = [Host] }, _clock,
            new FakeSearch(_ => Results(url))));
        var run = (await searches.SubmitAsync(caseId, ct))!;
        var worker = Worker(pages, searches, maxAttempts: 1);
        await worker.RunOnceAsync(ct);
        Assert.Equal((SearchRunStatus.Failed, 2), ((await _searches.GetAsync(run.SearchId, ct))!.Status, (await _cases.GetAsync(caseId, ct))!.CurrentRevision));
        Assert.Equal(3, await ReanalyseWithoutFoundFilesAsync(_caseService, caseId, ct));
        await ChangePageAsync(url, ct);

        Assert.Equal(1, await worker.RerunAsync(run.BatchId, ct));
        var done = await RunUntilSettledAsync(worker, run.SearchId, ct);

        Assert.Equal((SearchRunStatus.Completed, (int?)2, 3), (done.Status, done.Revision, (await _cases.GetAsync(caseId, ct))!.CurrentRevision));
    }

    // The intent is stored apart from the run's state: a run never meant to write reads none, and a save of the run keeps it.
    [Fact]
    public async Task A_write_intent_round_trips_and_a_run_without_one_reads_null()
    {
        var ct = TestContext.Current.CancellationToken;
        var caseId = await CaseAsync(ct);
        var run = (await Search(Pages(), new FakeSearch(_ => []), Host).SubmitAsync(caseId, ct))!;
        Assert.Null(await _searches.GetIntentAsync(run.SearchId, ct));

        await _searches.SaveIntentAsync(run.SearchId, new SearchWriteIntent(3, [new("搜尋網頁_a.json", "AB"), new("搜尋網頁_b.json", "CD")]), ct);
        await _searches.SaveAsync(run with { Status = SearchRunStatus.Waiting }, ct);

        var read = (await _searches.GetIntentAsync(run.SearchId, ct))!;
        Assert.Equal(3, read.BasisRevision);
        Assert.Equal([new("搜尋網頁_a.json", "AB"), new("搜尋網頁_b.json", "CD")], read.Files);
    }

    /// <summary>The search store, whose first save of a run COMPLETED fails as a full disk does.</summary>
    private sealed class CompletionFailsOnce(ISearchStore inner) : ISearchStore
    {
        private int _failures = 1;

        public Task QueueAsync(SearchRun run, NewJob job, CancellationToken ct) => inner.QueueAsync(run, job, ct);
        public Task<SearchRun?> GetAsync(string searchId, CancellationToken ct) => inner.GetAsync(searchId, ct);
        public Task SaveAsync(SearchRun run, CancellationToken ct) =>
            run.Status == SearchRunStatus.Completed && Interlocked.Decrement(ref _failures) >= 0 ? throw new IOException("disk") : inner.SaveAsync(run, ct);
        public Task SaveIntentAsync(string searchId, SearchWriteIntent intent, CancellationToken ct) => inner.SaveIntentAsync(searchId, intent, ct);
        public Task<SearchWriteIntent?> GetIntentAsync(string searchId, CancellationToken ct) => inner.GetIntentAsync(searchId, ct);
    }

    // Reads the page the day's job is queued under, as that job would.
    private static async Task FetchQueuedAsync(LocalPages pages, string url, CancellationToken ct)
    {
        var queued = (await pages.GetAsync(PageUrl.PageId(url), ct))!;
        Assert.Equal(PageStatus.Pending, queued.Status);
        await pages.FetchAsync(new PageJob(queued.PageId, url), (await pages.StoredAsync(queued.PageId, ct)).JobId!, lastAttempt: true, () => Task.CompletedTask, ct);
    }

    // Two runs of two Cases keep the same URL (external-sources.md#where-the-page-lives): the first to end releases the page;
    // the second then finds it gone, submits it again as a page not yet read, waits for it and concludes too. A re-analysis of
    // the first Case's stored input afterwards reads the page pinned with it, though no page is stored any more. With the wait
    // (Search:MaxWaitMinutes, 60) over before A ends, B still waits for the page it had to submit again, on that attempt and the
    // next, and pins it: a page settled before it went is not PAGE_NOT_SETTLED.
    [Theory]
    [InlineData(0)]
    [InlineData(61)]
    public async Task Two_runs_keeping_the_same_url_both_conclude_and_a_reanalysis_after_the_release_reads_the_pinned_page(int minutesBeforeA)
    {
        var ct = TestContext.Current.CancellationToken;
        var url = $"https://{Host}/s/1";
        var caseA = await CaseAsync(ct);
        var filesB = ListSearchFiles.Case(Name);
        var caseB = (await _caseService.CreateAsync("s-search-b", "e-search-b", TxtCaseReader.ReadFiles(filesB), ct, filesB)).CaseId;
        var pages = Pages();
        var searches = Search(pages, new FakeSearch(_ => Results(url)), Host);
        var runA = (await searches.SubmitAsync(caseA, ct))!;
        var runB = (await searches.SubmitAsync(caseB, ct))!;
        await Assert.ThrowsAsync<PagesPendingException>(() => RunAsync(searches, runA, ct));
        await Assert.ThrowsAsync<PagesPendingException>(() => RunAsync(searches, runB, ct));
        await FetchQueuedAsync(pages, url, ct);
        _clock.Advance(TimeSpan.FromMinutes(minutesBeforeA));

        Assert.Equal(2, (await RunAsync(searches, runA, ct)).Revision);
        Assert.Null(await pages.GetAsync(PageUrl.PageId(url), ct)); // released by A
        await Assert.ThrowsAsync<PagesPendingException>(() => RunAsync(searches, runB, ct)); // submitted again, PENDING
        await Assert.ThrowsAsync<PagesPendingException>(() => RunAsync(searches, runB, ct)); // still PENDING: still waited for
        await FetchQueuedAsync(pages, url, ct);
        Assert.Equal(2, (await RunAsync(searches, runB, ct)).Revision);
        Assert.Equal(("KEPT", "PINNED"), Outcome((await _searches.GetAsync(runB.SearchId, ct))!.Results![0]));

        Assert.Equal([(SearchRunStatus.Completed, 2), (SearchRunStatus.Completed, 2)],
            new[] { runA, runB }.Select(r => _searches.GetAsync(r.SearchId, ct).GetAwaiter().GetResult()!).Select(r => (r.Status, r.Revision)));
        Assert.Null(await pages.GetAsync(PageUrl.PageId(url), ct)); // released by B
        var stored = (await _cases.LatestInputAsync(caseA, ct))!;
        var again = (await _caseService.ReanalyzeAsync(caseA, TxtCaseReader.ReadFiles(stored), ct, stored))!;
        var person = Assert.Single(Assert.Single((await _cases.GetAnalysisAsync(caseA, again.CurrentRevision, ct))!.Result.Pages!).Persons);
        Assert.Equal((3, Name, RetrievalMode.SourceSearch), (again.CurrentRevision, person.Name, person.Mode));
    }

    /// <summary>The pages of <paramref name="inner"/>, whose release fails as an unreachable platform's does.</summary>
    private sealed class ReleaseFails(IReceivedPages inner) : IReceivedPages
    {
        public Task<IReadOnlyList<PageReceipt>> SubmitAsync(IReadOnlyList<string> canonicalUrls, bool transient, CancellationToken ct) => inner.SubmitAsync(canonicalUrls, transient, ct);
        public Task<PageRecord?> GetAsync(string pageId, CancellationToken ct) => inner.GetAsync(pageId, ct);
        public IAsyncEnumerable<SettledPage> GetAllAsync(IReadOnlyList<string> pageIds, TimeSpan wait, CancellationToken ct) => inner.GetAllAsync(pageIds, wait, ct);
        public Task ReleaseAsync(IReadOnlyList<string> pageIds, CancellationToken ct) =>
            throw new Aml.Core.SharedKernel.PlatformUnavailableException("The platform could not be reached (ConnectionError).");
    }

    // A release that fails neither fails nor retries the run: it completes with its revision, the job succeeds on its first
    // attempt, and the failure is told by the run's id and the exception's type alone; the one-day bound removes the page.
    [Fact]
    public async Task A_run_whose_release_fails_still_completes_and_the_failure_is_told_by_type()
    {
        var ct = TestContext.Current.CancellationToken;
        var caseId = await CaseAsync(ct);
        var pages = Pages();
        var told = new List<(string, string)>();
        var searches = Job(new SearchService(_searches, new ReleaseFails(pages), new SearchOptions { PageWait = TimeSpan.Zero, AllowedHosts = [Host] }, _clock,
            new FakeSearch(_ => Results($"https://{Host}/s/1")), releaseFailed: (id, error) => told.Add((id, error))));
        var run = (await searches.SubmitAsync(caseId, ct))!;

        var done = await RunUntilSettledAsync(Worker(pages, searches), run.SearchId, ct);

        Assert.Equal((SearchRunStatus.Completed, 2), (done.Status, done.Revision));
        var job = Assert.Single((await Worker(pages, searches).GetAsync(run.BatchId, ct))!.Items);
        Assert.Equal((JobStatus.Succeeded, 1), (job.Status, job.AttemptCount));
        Assert.Equal([(run.SearchId, "PlatformUnavailableException")], told);
        var pageId = PageUrl.PageId($"https://{Host}/s/1");
        Assert.NotNull(await pages.GetAsync(pageId, ct));
        _clock.Advance(PageReceiver.MaxAge);
        await pages.SubmitOneAsync($"https://{Host}/s/2", transient: false, ct);
        Assert.Null(await pages.GetAsync(pageId, ct));
    }

    /// <summary>The pages of <paramref name="inner"/>: a read with a wait records it and runs <see cref="DuringWait"/> (what
    /// settles meanwhile), then reads the store as the wait's end finds it; every submit recorded.</summary>
    private sealed class Waiting(LocalPages inner) : IReceivedPages
    {
        public Func<Task>? DuringWait { get; set; }
        public List<TimeSpan> Waits { get; } = [];
        public List<IReadOnlyList<string>> Submits { get; } = [];

        public Task<IReadOnlyList<PageReceipt>> SubmitAsync(IReadOnlyList<string> canonicalUrls, bool transient, CancellationToken ct)
        {
            Submits.Add(canonicalUrls);
            return inner.SubmitAsync(canonicalUrls, transient, ct);
        }

        public Task<PageRecord?> GetAsync(string pageId, CancellationToken ct) => inner.GetAsync(pageId, ct);
        public Task ReleaseAsync(IReadOnlyList<string> pageIds, CancellationToken ct) => inner.ReleaseAsync(pageIds, ct);

        public async IAsyncEnumerable<SettledPage> GetAllAsync(IReadOnlyList<string> pageIds, TimeSpan wait,
            [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken ct)
        {
            Waits.Add(wait);
            if (DuringWait is { } settle) await settle();
            await foreach (var page in inner.GetAllAsync(pageIds, TimeSpan.Zero, ct)) yield return page;
        }
    }

    private CaseSearchJob WaitingSearch(Waiting pages, params string[] urls) =>
        Job(new SearchService(_searches, pages, new SearchOptions { AllowedHosts = [Host] }, _clock, new FakeSearch(_ => Results(urls))));

    // The job reads its kept pages with the wait (Search:PageWaitSeconds, 30 s by default): a page that settles within it is
    // pinned in the same attempt, which completes the run.
    [Fact]
    public async Task A_run_whose_pages_settle_within_the_wait_completes_in_one_attempt()
    {
        var ct = TestContext.Current.CancellationToken;
        var caseId = await CaseAsync(ct);
        var url = $"https://{Host}/s/1";
        var inner = Pages();
        var pages = new Waiting(inner) { DuringWait = () => FetchQueuedAsync(inner, url, ct) };
        var searches = WaitingSearch(pages, url);
        var run = (await searches.SubmitAsync(caseId, ct))!;

        Assert.Equal(2, (await RunAsync(searches, run, ct)).Revision);

        Assert.Equal([TimeSpan.FromSeconds(30)], pages.Waits);
        Assert.Equal(("KEPT", "PINNED"), Outcome((await _searches.GetAsync(run.SearchId, ct))!.Results![0]));
    }

    // A page still PENDING after the wait defers the job (its attempt given back): the run is WAITING.
    [Fact]
    public async Task A_page_still_pending_after_the_wait_defers_the_job()
    {
        var ct = TestContext.Current.CancellationToken;
        var caseId = await CaseAsync(ct);
        var pages = new Waiting(Pages());
        var searches = WaitingSearch(pages, $"https://{Host}/s/1");
        var run = (await searches.SubmitAsync(caseId, ct))!;

        await Assert.ThrowsAsync<PagesPendingException>(() => RunAsync(searches, run, ct));

        Assert.Equal([TimeSpan.FromSeconds(30)], pages.Waits);
        Assert.Equal(SearchRunStatus.Waiting, (await _searches.GetAsync(run.SearchId, ct))!.Status);
    }

    // Past Search:MaxWaitMinutes the job will not wait for a page PENDING all along: that attempt asks with no wait, and the
    // run completes with the page PAGE_NOT_SETTLED.
    [Fact]
    public async Task Past_the_run_s_wait_the_attempt_asks_for_its_pages_with_no_wait()
    {
        var ct = TestContext.Current.CancellationToken;
        var caseId = await CaseAsync(ct);
        var pages = new Waiting(Pages());
        var searches = WaitingSearch(pages, $"https://{Host}/s/1");
        var run = (await searches.SubmitAsync(caseId, ct))!;
        await Assert.ThrowsAsync<PagesPendingException>(() => RunAsync(searches, run, ct));
        _clock.Advance(TimeSpan.FromMinutes(60));

        await RunAsync(searches, run, ct);

        Assert.Equal([TimeSpan.FromSeconds(30), TimeSpan.Zero], pages.Waits);
        Assert.Equal(("KEPT", "PAGE_NOT_SETTLED"), Outcome((await _searches.GetAsync(run.SearchId, ct))!.Results![0]));
    }

    // Two kept pages gone at once (released after they were read) are submitted again in one call, in the results' order,
    // and the job defers; the next attempt, the two read within its wait, completes without another submit.
    [Fact]
    public async Task Two_pages_gone_at_once_are_submitted_again_in_one_call_and_the_next_attempt_completes()
    {
        var ct = TestContext.Current.CancellationToken;
        var caseId = await CaseAsync(ct);
        string[] urls = [$"https://{Host}/s/1", $"https://{Host}/s/2"];
        _texts[urls[1]] = _texts[urls[0]];
        var inner = Pages();
        var pages = new Waiting(inner);
        var searches = WaitingSearch(pages, urls);
        var run = (await searches.SubmitAsync(caseId, ct))!;
        await Assert.ThrowsAsync<PagesPendingException>(() => RunAsync(searches, run, ct));
        foreach (var url in urls) await FetchQueuedAsync(inner, url, ct);
        await inner.ReleaseAsync([.. urls.Select(PageUrl.PageId)], ct);

        await Assert.ThrowsAsync<PagesPendingException>(() => RunAsync(searches, run, ct));
        Assert.Equal([urls, urls], pages.Submits);
        pages.DuringWait = async () => { foreach (var url in urls) await FetchQueuedAsync(inner, url, ct); };
        Assert.Equal(2, (await RunAsync(searches, run, ct)).Revision);

        Assert.Equal(2, pages.Submits.Count);
        Assert.Equal([("KEPT", "PINNED"), ("KEPT", "PINNED")], (await _searches.GetAsync(run.SearchId, ct))!.Results!.Take(2).Select(Outcome));
    }
}

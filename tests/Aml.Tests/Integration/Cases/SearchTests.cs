using Aml.Core.Cases;
using Aml.Core.Cases.State;
using Aml.Core.PartiesAndLists.Retrieval;
using Aml.Core.PublicTextReading.Pages;
using Aml.Core.Search;
using Aml.Infra.Cases.Txt;
using Aml.Infra.PublicTextReading.Persistence;
using Aml.Infra.Search.Persistence;
using Aml.Services.Cases.CaseJobs;
using Aml.Services.Host;
using Aml.Services.Jobs;
using Aml.Services.Ports;
using Aml.Services.PublicTextReading.Pages;
using Aml.Services.Search;
using Dapper;

namespace Aml.Tests.Integration.Cases;

/// <summary>
/// The grounding search's SEARCH_WEB job on SQLite (external-sources.md#grounding-search-source-3): a run queued with its job,
/// the queries sent to a fake provider, the kept pages fetched by their own FETCH_PAGE jobs while the search job defers
/// itself, the pages the gate lets through pinned into a new revision, a dead job's run FAILED, and the subject's name only
/// in the queries and the stored run. Invented names; pages served from memory.
/// </summary>
[Integration(typeof(CaseSearchJob))]
public sealed class SearchTests : ServiceTestBase
{
    private const string Name = "司徒標記";
    private const string Host = "news.example.test";

    private readonly ManualTimeProvider _clock = new(T0);
    private readonly PageStore _pageStore;
    private readonly SearchStore _searches;
    private readonly Dictionary<string, string> _texts = new(StringComparer.Ordinal);
    private readonly Dictionary<string, string> _redirects = new(StringComparer.Ordinal);
    private readonly System.Collections.Concurrent.ConcurrentQueue<(SearchId SearchId, SearchRunStatus Status, int Sent, int Kept)> _observed = new();

    public SearchTests()
    {
        _pageStore = new PageStore(_db);
        _searches = new SearchStore(_db);
        _texts[$"https://{Host}/s/1"] = $"〔本報記者／臺北報導〕被告{Name}涉嫌詐欺，遭臺北地檢署提起公訴。";
    }

    /// <summary>Answers every query with the results given, and records each query sent.</summary>
    private sealed class FakeSearch(Func<string, IReadOnlyList<WebSearchResult>> answer) : IWebSearch
    {
        public System.Collections.Concurrent.ConcurrentQueue<string> Queries { get; } = new();
        public string Provider => "fake";

        public Task<WebSearchAnswer> SearchAsync(string query, int count, CancellationToken ct)
        {
            Queries.Enqueue(query);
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
        Job(pages, new SearchOptions { PageWait = TimeSpan.Zero, AllowedHosts = allowed }, search,
            (id, status, sent, kept) => _observed.Enqueue((id, status, sent, kept)), cases: cases, readCase: readCase);

    private CaseSearchJob Job(IReceivedPages pages, SearchOptions options, IWebSearch? search, SearchObserver? observe = null,
        Action<SearchId, string>? releaseFailed = null, ICaseStore? cases = null, Func<IReadOnlyDictionary<string, string>, CaseInput>? readCase = null)
    {
        var kept = new KeptPages(pages, options, _clock, releaseFailed);
        return new(new SearchService(_searches, kept, options, _clock, search, observe), kept, cases ?? _cases, _caseService, new FakeCaseInputFiles(readCase ?? TxtCaseReader.ReadFiles));
    }

    private JobDispatcher Worker(LocalPages pages, CaseSearchJob searches, int maxAttempts = 3) =>
        new(_jobs, new BatchOptions { MaxAttempts = maxAttempts, RetryDelay = TimeSpan.Zero }, _clock, new CaseAnalysisJob(_caseService, new TxtCaseReader()), pages.Fetcher, searches);

    private async Task<CaseId> CaseAsync(CancellationToken ct)
    {
        var files = ListSearchFiles.Case(Name);
        return (await _caseService.CreateAsync("s-search", new TriggerEventId("e-search"), TxtCaseReader.ReadFiles(files), ct, files)).CaseId;
    }

    private async Task<SearchRun> RunUntilSettledAsync(JobDispatcher worker, SearchId searchId, CancellationToken ct)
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
        var job = Assert.Single((await Batches(_clock).GetAsync(run.BatchId, ct))!.Items);
        Assert.Equal((JobStatus.Pending, "SEARCH_PAGES_PENDING", 0), (job.Status, job.ErrorCode, job.AttemptCount));

        var done = await RunUntilSettledAsync(worker, run.SearchId, ct);

        Assert.Equal((SearchRunStatus.Completed, 2, (string?)null), (done.Status, done.Revision, done.Problem));
        Assert.Equal([("KEPT", "PINNED"), ("NOT_ALLOWED", null), ("DUPLICATE_URL", null), ("NOT_ALLOWED", null)], done.Results!.Select(Outcome));
        Assert.Equal(PageStatus.Read, done.Results![0].PageStatus);
        job = Assert.Single((await Batches(_clock).GetAsync(run.BatchId, ct))!.Items);
        Assert.Equal((JobStatus.Succeeded, (CaseId?)caseId, 2, 1), (job.Status, job.CaseId, job.AnalysisRevision, job.AttemptCount));
        var revision = (await _cases.GetAnalysisAsync(caseId, 2, ct))!;
        var person = Assert.Single(Assert.Single(revision.Result.Pages!).Persons);
        Assert.Equal((Name, RetrievalMode.SourceSearch, true), (person.Name, person.Mode, person.Candidate));
        Assert.Contains(revision.Result.Hits, h => h.Profile.ProfileKey == person.ProfileKey);
        Assert.Contains(revision.Lineage!.InputFiles, f => f.Name == PageSnapshots.FoundFileName(done.Results![0].PageId!.Value));
        // The page was submitted transient and released once the revision held it: no page row and no fetch job are left.
        await using (var c = await _db.OpenAsync(ct))
            Assert.Equal((0, 0), (await c.QuerySingleAsync<int>("SELECT COUNT(*) FROM web_page"), await c.QuerySingleAsync<int>("SELECT COUNT(*) FROM job WHERE job_type = 'FETCH_PAGE'")));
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
        var gemini = new Infra.Search.Gemini.GeminiWebSearch(new HttpClient(web), new("test-key", "test-model", new Uri("https://gemini.example.test/"), TimeSpan.FromSeconds(10)), WebStub.Dns(), _clock);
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
        Assert.Equal(1, await Batches(_clock).RerunAsync(run.BatchId, ct));
        var requeued = (await _searches.GetAsync(run.SearchId, ct))!;
        Assert.Equal((SearchRunStatus.Queued, (string?)null, (DateTimeOffset?)null), (requeued.Status, requeued.Problem, requeued.CompletedAt));
        var done = await RunUntilSettledAsync(worker, run.SearchId, ct);
        Assert.Equal((SearchRunStatus.Completed, (string?)null, 2), (done.Status, done.Problem, done.Revision));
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
        Assert.Equal(1, await Batches(_clock).RerunAsync(run.BatchId, ct));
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
        await _cases.CreateAsync(new CaseRecord(new CaseId("case-r0"), "s-r0", new TriggerEventId("e-r0"), CaseStatus.Open, 0, null, T0, T0), ct);

        Assert.Null(await Search(Pages(), new FakeSearch(_ => []), Host).SubmitAsync(new CaseId("case-r0"), ct));
        await using var c = await _db.OpenAsync(ct);
        Assert.Equal(0, await c.QuerySingleAsync<int>("SELECT COUNT(*) FROM search_run"));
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
        Assert.Null(await searches.SubmitAsync(new CaseId("no-such-case"), ct));
        await using var c = await _db.OpenAsync(ct);
        Assert.Equal(2, await c.QuerySingleAsync<int>("SELECT COUNT(*) FROM job WHERE job_type = 'SEARCH_WEB'"));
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
        var warnings = new System.Collections.Concurrent.ConcurrentQueue<string>();
        var worker = Worker(pages, searches, maxAttempts: 1);
        worker.Warn = warnings.Enqueue;
        var run = (await searches.SubmitAsync(caseId, ct))!;

        var done = await RunUntilSettledAsync(worker, run.SearchId, ct);

        Assert.Equal(providerThrows ? (SearchRunStatus.Failed, "EXCEPTION:HttpRequestException") : (SearchRunStatus.Completed, null), (done.Status, done.Problem));
        Assert.NotEmpty(provider.Queries);
        Assert.All(provider.Queries, q => Assert.Contains(Name, q, StringComparison.Ordinal));
        await using var c = await _db.OpenAsync(ct);
        // Stored JSON writes the name escaped (\uXXXX): both spellings are looked for.
        var escaped = System.Text.Json.JsonSerializer.Serialize(Name, AmlJson.Options).Trim('"');
        var runJson = await c.QuerySingleAsync<string>("SELECT run_json FROM search_run WHERE search_id = @id", new { id = run.SearchId.ToString() });
        Assert.Equal(!providerThrows, runJson.Contains(escaped, StringComparison.Ordinal));
        Assert.Equal($"{{\"searchId\":\"{run.SearchId}\"}}", await c.QuerySingleAsync<string>("SELECT payload FROM job WHERE job_id = @id", new { id = run.JobId.ToString() }));
        var jobs = (await c.QueryAsync("SELECT * FROM job")).Cast<IDictionary<string, object>>().ToList();
        Assert.Contains(jobs, j => (string)j["error_code"] == (providerThrows ? "EXCEPTION:HttpRequestException" : null));
        // The page the run kept was released at its end, with its fetch job: no page row is left to scan.
        var pageRows = (await c.QueryAsync("SELECT * FROM web_page")).Cast<IDictionary<string, object>>().ToList();
        Assert.Empty(pageRows);
        var elsewhere = jobs.Concat(pageRows).SelectMany(r => r.Select(col => $"{col.Key}={col.Value}")).ToList();
        elsewhere.Add(System.Text.Json.JsonSerializer.Serialize((await Batches(_clock).GetAsync(run.BatchId, ct))!.Items, AmlJson.Options));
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
        Assert.Equal([PageSnapshots.FoundFileName(done.Results![1].PageId!.Value)], input.Keys.Where(PageSnapshots.IsFile));
    }

    // Read a page now, as its FETCH_PAGE job would, so a search finds it READ: received by URL, so kept.
    private static async Task ReadAsync(LocalPages pages, string url, CancellationToken ct)
    {
        var queued = await pages.SubmittedPageAsync(url, transient: false, ct);
        await pages.FetchAsync(new PageJob(queued.PageId, url), (await pages.StoredAsync(queued.PageId, ct)).JobId!, lastAttempt: true, () => Task.CompletedTask, ct);
    }

    private Task<(CaseId CaseId, int? Revision)> RunAsync(CaseSearchJob searches, SearchRun run, CancellationToken ct, Func<Task>? beforeWrite = null) =>
        _db.RunHeldAsync(searches, run, ct, beforeWrite);

    // The intent is stored apart from the run's state: a run never meant to write reads none, and a save of the run keeps it.
    [Fact]
    public async Task A_write_intent_round_trips_and_a_run_without_one_reads_null()
    {
        var ct = TestContext.Current.CancellationToken;
        var caseId = await CaseAsync(ct);
        var run = (await Search(Pages(), new FakeSearch(_ => []), Host).SubmitAsync(caseId, ct))!;
        Assert.Null(await _searches.GetIntentAsync(run.SearchId, ct));

        await _db.HoldAsync(run, ct);
        var intent = new SearchWriteIntent(3, [new("搜尋網頁_a.json", "AB"), new("搜尋網頁_b.json", "CD")]);
        Assert.False(await _searches.SaveIntentAsync(run.SearchId, intent, "another", ct));
        Assert.Null(await _searches.GetIntentAsync(run.SearchId, ct));
        Assert.True(await _searches.SaveIntentAsync(run.SearchId, intent, SearchAttempts.Owner, ct));
        Assert.True(await _searches.SaveAsync(run with { Status = SearchRunStatus.Waiting }, SearchAttempts.Owner, ct));

        var read = (await _searches.GetIntentAsync(run.SearchId, ct))!;
        Assert.Equal(3, read.BasisRevision);
        Assert.Equal([new("搜尋網頁_a.json", "AB"), new("搜尋網頁_b.json", "CD")], read.Files);
    }

    // Reads the page the day's job is queued under, as that job would.
    private static async Task FetchQueuedAsync(LocalPages pages, string url, CancellationToken ct)
    {
        var queued = (await pages.GetAsync(PageId.Of(url), ct))!;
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
        var caseB = (await _caseService.CreateAsync("s-search-b", new TriggerEventId("e-search-b"), TxtCaseReader.ReadFiles(filesB), ct, filesB)).CaseId;
        var pages = Pages();
        var searches = Search(pages, new FakeSearch(_ => Results(url)), Host);
        var runA = (await searches.SubmitAsync(caseA, ct))!;
        var runB = (await searches.SubmitAsync(caseB, ct))!;
        await Assert.ThrowsAsync<PagesPendingException>(() => RunAsync(searches, runA, ct));
        await Assert.ThrowsAsync<PagesPendingException>(() => RunAsync(searches, runB, ct));
        await FetchQueuedAsync(pages, url, ct);
        _clock.Advance(TimeSpan.FromMinutes(minutesBeforeA));

        Assert.Equal(2, (await RunAsync(searches, runA, ct)).Revision);
        Assert.Null(await pages.GetAsync(PageId.Of(url), ct)); // released by A
        await Assert.ThrowsAsync<PagesPendingException>(() => RunAsync(searches, runB, ct)); // submitted again, PENDING
        await Assert.ThrowsAsync<PagesPendingException>(() => RunAsync(searches, runB, ct)); // still PENDING: still waited for
        await FetchQueuedAsync(pages, url, ct);
        Assert.Equal(2, (await RunAsync(searches, runB, ct)).Revision);
        Assert.Equal(("KEPT", "PINNED"), Outcome((await _searches.GetAsync(runB.SearchId, ct))!.Results![0]));

        Assert.Equal([(SearchRunStatus.Completed, 2), (SearchRunStatus.Completed, 2)],
            new[] { runA, runB }.Select(r => _searches.GetAsync(r.SearchId, ct).GetAwaiter().GetResult()!).Select(r => (r.Status, r.Revision)));
        Assert.Null(await pages.GetAsync(PageId.Of(url), ct)); // released by B
        var stored = (await _cases.LatestInputAsync(caseA, ct))!;
        var again = (await _caseService.ReanalyzeAsync(caseA, TxtCaseReader.ReadFiles(stored), ct, stored))!;
        var person = Assert.Single(Assert.Single((await _cases.GetAnalysisAsync(caseA, again.CurrentRevision, ct))!.Result.Pages!).Persons);
        Assert.Equal((3, Name, RetrievalMode.SourceSearch), (again.CurrentRevision, person.Name, person.Mode));
    }

    // A job naming no run, its searchId missing or null, is a missing field: dead-lettered at once.
    [Theory]
    [InlineData("{}")]
    [InlineData("{\"searchId\":null}")]
    public async Task A_job_naming_no_run_is_dead_lettered_as_an_invalid_payload(string payload)
    {
        var ct = TestContext.Current.CancellationToken;
        var pages = Pages();
        await _jobs.EnqueueAsync("j1", JobTypes.SearchWeb, "b1", "k1", payload, T0, ct);

        Assert.Equal(1, await Worker(pages, Search(pages, new FakeSearch(_ => []), Host)).RunOnceAsync(ct));

        var item = Assert.Single(await _jobs.ListItemsAsync(new("b1"), ct));
        Assert.Equal((JobStatus.DeadLetter, JobOutcome.InvalidPayload, 1), (item.Status, item.ErrorCode, item.AttemptCount));
    }

    /// <summary>The pages of <paramref name="inner"/>, whose release fails as an unreachable platform's does.</summary>
    private sealed class ReleaseFails(IReceivedPages inner) : IReceivedPages
    {
        public Task<IReadOnlyList<PageReceipt>> SubmitAsync(IReadOnlyList<string> canonicalUrls, bool transient, CancellationToken ct) => inner.SubmitAsync(canonicalUrls, transient, ct);
        public Task<PageRecord?> GetAsync(PageId pageId, CancellationToken ct) => inner.GetAsync(pageId, ct);
        public IAsyncEnumerable<SettledPage> GetAllAsync(IReadOnlyList<PageId> pageIds, TimeSpan wait, CancellationToken ct) => inner.GetAllAsync(pageIds, wait, ct);
        public Task ReleaseAsync(IReadOnlyList<PageId> pageIds, CancellationToken ct) =>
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
        var told = new List<(SearchId, string)>();
        var searches = Job(new ReleaseFails(pages), new SearchOptions { PageWait = TimeSpan.Zero, AllowedHosts = [Host] },
            new FakeSearch(_ => Results($"https://{Host}/s/1")), releaseFailed: (id, error) => told.Add((id, error)));
        var run = (await searches.SubmitAsync(caseId, ct))!;

        var done = await RunUntilSettledAsync(Worker(pages, searches), run.SearchId, ct);

        Assert.Equal((SearchRunStatus.Completed, 2), (done.Status, done.Revision));
        var job = Assert.Single((await Batches(_clock).GetAsync(run.BatchId, ct))!.Items);
        Assert.Equal((JobStatus.Succeeded, 1), (job.Status, job.AttemptCount));
        Assert.Equal([(run.SearchId, "PlatformUnavailableException")], told);
        var pageId = PageId.Of($"https://{Host}/s/1");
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

        public Task<PageRecord?> GetAsync(PageId pageId, CancellationToken ct) => inner.GetAsync(pageId, ct);
        public Task ReleaseAsync(IReadOnlyList<PageId> pageIds, CancellationToken ct) => inner.ReleaseAsync(pageIds, ct);

        public async IAsyncEnumerable<SettledPage> GetAllAsync(IReadOnlyList<PageId> pageIds, TimeSpan wait,
            [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken ct)
        {
            Waits.Add(wait);
            if (DuringWait is { } settle) await settle();
            await foreach (var page in inner.GetAllAsync(pageIds, TimeSpan.Zero, ct)) yield return page;
        }
    }
}

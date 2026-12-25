using Aml.Core.Cases;
using Aml.Core.Cases.State;
using Aml.Core.PublicTextReading.Pages;
using Aml.Core.Search;
using Aml.Infra.Cases.Txt;
using Aml.Infra.PublicTextReading.Persistence;
using Aml.Infra.Search.Persistence;
using Aml.Services.Cases;
using Aml.Services.Cases.CaseJobs;
using Aml.Services.Jobs;
using Aml.Services.Ports;
using Aml.Services.PublicTextReading.Pages;
using Aml.Services.PublicTextReading.Stages;
using Aml.Services.Search;
using Dapper;

namespace Aml.Tests.Architecture.Cases;

/// <summary>
/// The grounding search's SEARCH_WEB job on SQLite (external-sources.md#grounding-search-source-3) under retries, races
/// and waits: one submit for the kept pages, failed calls retried or dead-lettered, a missing stage answer deferring
/// the job, interleaved runs, replaced inputs and failed writes, and the wait for the pages. Invented names; pages
/// served from memory.
/// </summary>
[Architecture(typeof(CaseSearchJob))]
public sealed class SearchRetryTests : ServiceTestBase
{
    private const string Name = "司徒標記";
    private const string Host = "news.example.test";

    private readonly ManualTimeProvider _clock = new(T0);
    private readonly PageStore _pageStore;
    private readonly SearchStore _searches;
    private readonly Dictionary<string, string> _texts = new(StringComparer.Ordinal);
    private readonly Dictionary<string, string> _redirects = new(StringComparer.Ordinal);
    private readonly System.Collections.Concurrent.ConcurrentQueue<(SearchId SearchId, SearchRunStatus Status, int Sent, int Kept)> _observed = new();

    public SearchRetryTests()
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

    private static IReadOnlyList<WebSearchResult> Results(params string[] urls) => [.. urls.Select((u, i) => new WebSearchResult(i + 1, u, "標題", "摘要"))];

    // A page served from memory: its text, at the URL it redirects to when one is given, or robots.txt refusing it when none is served.
    private LocalPages Pages(IPageJudge? judge = null) =>
        new(_pageStore, (url, _) => Task.FromResult(_texts.TryGetValue(url.AbsoluteUri, out var text)
            ? new PageFetch(_redirects.GetValueOrDefault(url.AbsoluteUri, url.AbsoluteUri), "text/html", PageSnapshots.TextHash(text), "標題", text)
            : new PageFetch(url.AbsoluteUri, "text/html", null, null, null, PageProblems.RobotsDisallowed)), _clock, pageJudge: judge);

    private CaseSearchJob Search(LocalPages pages, IWebSearch? search, params string[] allowed) => Search(pages, search, _cases, TxtCaseReader.ReadFiles, allowed);

    private CaseSearchJob Search(LocalPages pages, IWebSearch? search, ICaseStore cases, Func<IReadOnlyDictionary<string, string>, CaseInput> readCase, params string[] allowed) =>
        Job(_searches, pages, search, allowed, NoWait, (id, status, sent, kept) => _observed.Enqueue((id, status, sent, kept)), cases, readCase);

    private static readonly SearchOptions NoWait = new() { PageWait = TimeSpan.Zero };

    private CaseSearchJob Job(ISearchStore store, IReceivedPages pages, IWebSearch? provider, string[] allowed, SearchOptions? options = null, SearchObserver? observe = null,
        ICaseStore? cases = null, Func<IReadOnlyDictionary<string, string>, CaseInput>? readCase = null)
    {
        options ??= new SearchOptions();
        var search = provider is null ? null : new GroundingSearch(provider, new PageReceiver(_pageStore, _clock), allowed, _clock);
        return new(new SearchService(store, options, _clock, search, observe), new KeptPages(pages, options, _clock), cases ?? _cases, _caseService,
            new FakeCaseInputFiles(readCase ?? TxtCaseReader.ReadFiles));
    }

    /// <summary>
    /// The Case store, writing once right after the first read of the Case or of its latest input once armed, whichever comes
    /// first: so the write lands between the search's two reads in either order.
    /// </summary>
    private sealed class WriteBetweenTheReads(ICaseStore inner) : ICaseStore
    {
        private Func<Task>? _pending;

        public void Arm(Func<Task> writeOnce) => _pending = writeOnce;

        public async Task<IReadOnlyDictionary<string, string>?> LatestInputAsync(CaseId caseId, CancellationToken ct) =>
            await AfterFirstRead(await inner.LatestInputAsync(caseId, ct));

        public async Task<CaseRecord?> GetAsync(CaseId caseId, CancellationToken ct) => await AfterFirstRead(await inner.GetAsync(caseId, ct));

        private async Task<T> AfterFirstRead<T>(T read)
        {
            if (Interlocked.Exchange(ref _pending, null) is { } write) await write();
            return read;
        }

        public Task<CaseRecord> CreateAsync(CaseRecord record, CancellationToken ct) => inner.CreateAsync(record, ct);
        public Task<bool> AcceptAnalysisAsync(AnalysisRecord analysis, CaseStatus status, IReadOnlyDictionary<string, string>? files, CancellationToken ct) =>
            inner.AcceptAnalysisAsync(analysis, status, files, ct);
        public Task<AnalysisRecord?> GetAnalysisAsync(CaseId caseId, int revision, CancellationToken ct) => inner.GetAnalysisAsync(caseId, revision, ct);
        public Task<IReadOnlyList<RevisionLine>> RevisionsAsync(CaseId caseId, CancellationToken ct) => inner.RevisionsAsync(caseId, ct);
        public Task<IReadOnlyList<CaseRecord>> SearchAsync(CaseQuery query, (DateTimeOffset At, string Id)? after, int limit, CancellationToken ct) =>
            inner.SearchAsync(query, after, limit, ct);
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

    // The second query fails twice, the last retry past Search:MaxWaitMinutes: the first, answered and stored, is not asked again;
    // the wait counts from the last answer, so the page is waited for and pinned, and in the second query it is a duplicate.
    [Fact]
    public async Task A_failed_query_is_retried_without_repeating_one_already_answered()
    {
        var ct = TestContext.Current.CancellationToken;
        var caseId = await CaseAsync(ct);
        var pages = Pages();
        var url = $"https://{Host}/s/1";
        var failures = 2;
        var provider = new FakeSearch(query => query.Contains("起訴", StringComparison.Ordinal) && failures-- > 0 ? throw new WebSearchUnavailableException("down") : Results(url));
        var searches = Job(_searches, pages, provider, [Host], NoWait);
        var run = (await searches.SubmitAsync(caseId, ct))!;

        await Assert.ThrowsAsync<WebSearchUnavailableException>(() => RunAsync(searches, run, ct));
        var stored = (await _searches.GetAsync(run.SearchId, ct))!;
        Assert.Equal((SearchRunStatus.Queued, null, 1, 1), (stored.Status, stored.SearchedAt, stored.Queries!.Count, stored.Results!.Count));
        await Assert.ThrowsAsync<WebSearchUnavailableException>(() => RunAsync(searches, run, ct));
        _clock.Advance(TimeSpan.FromMinutes(61));
        await Assert.ThrowsAsync<PagesPendingException>(() => RunAsync(searches, run, ct));
        Assert.Equal(_clock.GetUtcNow(), (await _searches.GetAsync(run.SearchId, ct))!.SearchedAt);
        await FetchQueuedAsync(pages, url, ct);

        Assert.Equal(2, (await RunAsync(searches, run, ct)).Revision);
        Assert.Equal([1, 3], provider.Queries.GroupBy(q => q).Select(q => q.Count()));
        Assert.Equal([(1, ("KEPT", "PINNED")), (2, ("DUPLICATE_URL", null))], (await _searches.GetAsync(run.SearchId, ct))!.Results!.Select(r => (r.Query, Outcome(r))));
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
        var first = Assert.Single((await Batches(_clock).GetAsync(run.BatchId, ct))!.Items);
        Assert.Equal((firstJob, firstCode, 1), (Aml.Core.SharedKernel.EnumCodes.Code(first.Status), first.ErrorCode, first.AttemptCount));

        var done = await RunUntilSettledAsync(worker, run.SearchId, ct);

        Assert.Equal((runStatus, runProblem), (Aml.Core.SharedKernel.EnumCodes.Code(done.Status), done.Problem));
        var job = Assert.Single((await Batches(_clock).GetAsync(run.BatchId, ct))!.Items);
        Assert.Equal((lastJob, attempts), (Aml.Core.SharedKernel.EnumCodes.Code(job.Status), job.AttemptCount));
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

        var job = Assert.Single((await Batches(_clock).GetAsync(run.BatchId, ct))!.Items);
        Assert.Equal((JobStatus.Pending, "STAGE_NO_ANSWER", 1), (job.Status, job.ErrorCode, job.AttemptCount));
        Assert.Equal(SearchRunStatus.Waiting, (await _searches.GetAsync(run.SearchId, ct))!.Status);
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

    // Read a page now, as its FETCH_PAGE job would, so a search finds it READ: received by URL, so kept.
    private static async Task ReadAsync(LocalPages pages, string url, CancellationToken ct)
    {
        var queued = await pages.SubmittedPageAsync(url, transient: false, ct);
        await pages.FetchAsync(new PageJob(queued.PageId, url), (await pages.StoredAsync(queued.PageId, ct)).JobId!, lastAttempt: true, () => Task.CompletedTask, ct);
    }

    private Task<(CaseId CaseId, int? Revision)> RunAsync(CaseSearchJob searches, SearchRun run, CancellationToken ct, Func<Task>? beforeWrite = null) =>
        _db.RunHeldAsync(searches, run, ct, beforeWrite);

    // The lease is checked before each query, a paid call: lost after the first one's answer was stored, the second is not sent.
    [Fact]
    public async Task An_attempt_that_lost_its_lease_sends_no_further_query()
    {
        var ct = TestContext.Current.CancellationToken;
        var caseId = await CaseAsync(ct);
        var provider = new FakeSearch(_ => Results($"https://{Host}/s/1"));
        var searches = Search(Pages(), provider, Host);
        var run = (await searches.SubmitAsync(caseId, ct))!;

        await Assert.ThrowsAsync<InvalidOperationException>(() => RunAsync(searches, run, ct, async () =>
        {
            if ((await _searches.GetAsync(run.SearchId, ct))!.Queries is { Count: 1 }) throw new InvalidOperationException("lease lost");
        }));

        Assert.Single(provider.Queries);
    }

    // An attempt pauses past its lease after renewing it for its first query; another takes the job and completes the run.
    [Fact]
    public async Task An_attempt_paused_past_its_lease_does_not_write_over_the_run_another_completed()
    {
        var ct = TestContext.Current.CancellationToken;
        var caseId = await CaseAsync(ct);
        var pages = Pages();
        await ReadAsync(pages, $"https://{Host}/s/1", ct);
        var searches = Search(pages, new FakeSearch(_ => Results($"https://{Host}/s/1")), Host);
        var run = (await searches.SubmitAsync(caseId, ct))!;

        await Assert.ThrowsAsync<InvalidOperationException>(() => RunAsync(searches, run, ct,
            async () => Assert.Equal(2, (await _db.RunHeldAsync(searches, run, ct, owner: "another")).Revision)));

        var stored = (await _searches.GetAsync(run.SearchId, ct))!;
        Assert.Equal((SearchRunStatus.Completed, (int?)2, 2), (stored.Status, stored.Revision, (await _cases.GetAsync(caseId, ct))!.CurrentRevision));
    }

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
        Assert.Equal(Enumerable.Range(1, 2).Select(i => PageSnapshots.FoundFileName(PageId.Of($"https://{Host}/s/{i}"))).Order(StringComparer.Ordinal),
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
        Assert.Equal((changed[ChangedProfile], true), (input[ChangedProfile], input.ContainsKey(PageSnapshots.FoundFileName(PageId.Of($"https://{Host}/s/1")))));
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
        var deferred = Assert.Single((await Batches(_clock).GetAsync(run.BatchId, ct))!.Items);
        Assert.Equal((JobStatus.Pending, CasePageReanalysis.InputSuperseded, 0, (int?)null),
            (deferred.Status, deferred.ErrorCode, deferred.AttemptCount, deferred.AnalysisRevision));

        await worker.RunOnceAsync(ct);
        var done = Assert.Single((await Batches(_clock).GetAsync(run.BatchId, ct))!.Items);
        var input = (await _cases.LatestInputAsync(caseId, ct))!;
        Assert.Equal((JobStatus.Succeeded, 1, (int?)3, changed[ChangedProfile], true),
            (done.Status, done.AttemptCount, done.AnalysisRevision, input[ChangedProfile], input.ContainsKey(PageSnapshots.FoundFileName(PageId.Of($"https://{Host}/s/1")))));
    }

    private static readonly string ChangedProfile = ListSearchFiles.FileName("90000188");

    // A Case on Profile 90000188 with a queued search finding one READ page; once armed, the Case store writes revision 2 (the
    // Profile file changed, sent on request) right after the search's first read of the Case or its input.
    private async Task<(CaseId CaseId, Dictionary<string, string> Changed, CaseSearchJob Searches, SearchRun Run)> SearchWithRevisionBetweenTheReadsAsync(CancellationToken ct)
    {
        const string id = "90000188";
        var files = ListSearchFiles.Case(Name, tableRows: [id]);
        files[ChangedProfile] = ListSearchFiles.Profile(id, [Name], []);
        var caseId = (await _caseService.CreateAsync("s-search", new TriggerEventId("e-search"), TxtCaseReader.ReadFiles(files), ct, files)).CaseId;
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
        Assert.DoesNotContain(PageSnapshots.FoundFileName(done.Results[1].PageId!.Value), input.Keys);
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
        await StoppedBeforeCompletionAsync(first, ct);
        Assert.Equal(2, (await RunAsync(searches, first, ct)).Revision);
        var second = (await searches.SubmitAsync(caseId, ct))!;
        Assert.Null((await RunAsync(searches, second, ct)).Revision);

        Assert.Equal((SearchRunStatus.Completed, (int?)2), ((await _searches.GetAsync(first.SearchId, ct))!.Status, (await _searches.GetAsync(first.SearchId, ct))!.Revision));
        Assert.Equal(("PINNED", (int?)null), (Outcome((await _searches.GetAsync(second.SearchId, ct))!.Results![0]).Use, (await _searches.GetAsync(second.SearchId, ct))!.Revision));
        Assert.Equal(3, (await _cases.GetAsync(caseId, ct))!.CurrentRevision);
        Assert.Equal(first.SearchId, PageSnapshots.SearchId((await _cases.LatestInputAsync(caseId, ct))![PageSnapshots.FoundFileName(PageId.Of($"https://{Host}/s/1"))]));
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
        var searches = Job(store, pages, new FakeSearch(_ => Results(url)), [Host], NoWait);
        var run = (await searches.SubmitAsync(caseId, ct))!;
        var worker = Worker(pages, searches);

        await worker.RunOnceAsync(ct);
        Assert.Equal((2, SearchRunStatus.Waiting), ((await _cases.GetAsync(caseId, ct))!.CurrentRevision, (await _searches.GetAsync(run.SearchId, ct))!.Status));
        if (pageChanged)
        {
            await using var c = await _db.OpenAsync(ct);
            Assert.Equal(1, await c.ExecuteAsync("UPDATE web_page SET title = '另一標題' WHERE page_id = @pageId", new { pageId = PageId.Of(url).ToString() }));
        }
        var done = await RunUntilSettledAsync(worker, run.SearchId, ct);

        var job = Assert.Single((await Batches(_clock).GetAsync(run.BatchId, ct))!.Items);
        Assert.Equal((SearchRunStatus.Completed, (int?)2, 2, JobStatus.Succeeded, (int?)2),
            (done.Status, done.Revision, (await _cases.GetAsync(caseId, ct))!.CurrentRevision, job.Status, job.AnalysisRevision));
    }

    // A found file naming no run (one given with a re-analysis's files) is never taken for this run's: its retry, the page held as it is,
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
        var name = PageSnapshots.FoundFileName(PageId.Of($"https://{Host}/s/1"));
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
        Assert.True(await _searches.SaveAsync((await _searches.GetAsync(run.SearchId, ct))! with { Status = SearchRunStatus.Waiting, Revision = null, CompletedAt = null }, SearchAttempts.Owner, ct));

    // A re-analysis on request whose files leave out the found pages: the input replaced, the search's files gone from it.
    private async Task<int> ReanalyseWithoutFoundFilesAsync(CaseService analyses, CaseId caseId, CancellationToken ct)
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
        Assert.Equal(1, await c.ExecuteAsync("UPDATE web_page SET title = '另一標題' WHERE page_id = @pageId", new { pageId = PageId.Of(url).ToString() }));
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
        var searches = Job(new CompletionFailsOnce(_searches), pages, new FakeSearch(_ => Results(url)), [Host], NoWait);
        var run = (await searches.SubmitAsync(caseId, ct))!;
        var worker = Worker(pages, searches, maxAttempts: 1);
        await worker.RunOnceAsync(ct);
        Assert.Equal((SearchRunStatus.Failed, 2), ((await _searches.GetAsync(run.SearchId, ct))!.Status, (await _cases.GetAsync(caseId, ct))!.CurrentRevision));
        Assert.Equal(3, await ReanalyseWithoutFoundFilesAsync(_caseService, caseId, ct));
        await ChangePageAsync(url, ct);

        Assert.Equal(1, await Batches(_clock).RerunAsync(run.BatchId, ct));
        var done = await RunUntilSettledAsync(worker, run.SearchId, ct);

        Assert.Equal((SearchRunStatus.Completed, (int?)2, 3), (done.Status, done.Revision, (await _cases.GetAsync(caseId, ct))!.CurrentRevision));
    }

    /// <summary>The search store, whose first save of a run COMPLETED fails as a full disk does.</summary>
    private sealed class CompletionFailsOnce(ISearchStore inner) : ISearchStore
    {
        private int _failures = 1;

        public Task QueueAsync(SearchRun run, NewJob job, CancellationToken ct) => inner.QueueAsync(run, job, ct);
        public Task<SearchRun?> GetAsync(SearchId searchId, CancellationToken ct) => inner.GetAsync(searchId, ct);
        public Task<SearchRun?> LatestAsync(CaseId caseId, CancellationToken ct) => inner.LatestAsync(caseId, ct);
        public Task<bool> SaveAsync(SearchRun run, string leaseOwner, CancellationToken ct) =>
            run.Status == SearchRunStatus.Completed && Interlocked.Decrement(ref _failures) >= 0 ? throw new IOException("disk") : inner.SaveAsync(run, leaseOwner, ct);
        public Task<bool> SaveIntentAsync(SearchId searchId, SearchWriteIntent intent, string leaseOwner, CancellationToken ct) => inner.SaveIntentAsync(searchId, intent, leaseOwner, ct);
        public Task<SearchWriteIntent?> GetIntentAsync(SearchId searchId, CancellationToken ct) => inner.GetIntentAsync(searchId, ct);
    }

    // Reads the page the day's job is queued under, as that job would.
    private static async Task FetchQueuedAsync(LocalPages pages, string url, CancellationToken ct)
    {
        var queued = (await pages.GetAsync(PageId.Of(url), ct))!;
        Assert.Equal(PageStatus.Pending, queued.Status);
        await pages.FetchAsync(new PageJob(queued.PageId, url), (await pages.StoredAsync(queued.PageId, ct)).JobId!, lastAttempt: true, () => Task.CompletedTask, ct);
    }

    /// <summary>The pages of <paramref name="inner"/>: a read with a wait records it and runs <see cref="DuringWait"/> (what
    /// settles meanwhile), then reads the store as the wait's end finds it.</summary>
    private sealed class Waiting(LocalPages inner) : IReceivedPages
    {
        public Func<Task>? DuringWait { get; set; }
        public List<TimeSpan> Waits { get; } = [];

        public Task<IReadOnlyList<PageReceipt>> SubmitAsync(IReadOnlyList<string> canonicalUrls, CancellationToken ct) => inner.SubmitAsync(canonicalUrls, ct);
        public Task<PageRecord?> GetAsync(PageId pageId, CancellationToken ct) => inner.GetAsync(pageId, ct);

        public async IAsyncEnumerable<SettledPage> GetAllAsync(IReadOnlyList<PageId> pageIds, TimeSpan wait,
            [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken ct)
        {
            Waits.Add(wait);
            if (DuringWait is { } settle) await settle();
            await foreach (var page in inner.GetAllAsync(pageIds, TimeSpan.Zero, ct)) yield return page;
        }
    }

    private CaseSearchJob WaitingSearch(Waiting pages, params string[] urls) =>
        Job(_searches, pages, new FakeSearch(_ => Results(urls)), [Host]);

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

    // An attempt stands still between its announced write and the write itself, past its lease and its page's bound; another finds the
    // page gone and ends the run with a revision, also where the Case says one page unread already, an earlier run's: on it the
    // first's write, made after all, is refused.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task An_attempt_standing_still_before_its_write_past_the_bound_writes_no_revision_no_run_names(bool saidAlready)
    {
        var ct = TestContext.Current.CancellationToken;
        var caseId = await CaseAsync(ct);
        var unsent = Unsent(new FakeSearch(_ => Results($"https://{Host}/s/1")));
        if (saidAlready) Assert.Equal(2, (await _clock.PassUntilAsync(RunAsync(unsent, (await unsent.SubmitAsync(caseId, ct))!, ct))).Revision);
        var written = saidAlready ? 3 : 2;
        var pages = Pages();
        await ReadAsync(pages, $"https://{Host}/s/1", ct);
        var searches = Search(pages, new FakeSearch(_ => Results($"https://{Host}/s/1")), Host);
        var run = (await searches.SubmitAsync(caseId, ct))!;
        var ended = 0;

        await Assert.ThrowsAsync<CaseInputSupersededException>(() => RunAsync(searches, run, ct, async () =>
        {
            if (await _searches.GetIntentAsync(run.SearchId, ct) is null || ended++ > 0) return;
            await using (var c = await _db.OpenAsync(ct)) await c.ExecuteAsync("DELETE FROM web_page");
            Assert.Equal(written, (await _db.RunHeldAsync(searches, run, ct, owner: "another")).Revision);
        }));

        var stored = (await _searches.GetAsync(run.SearchId, ct))!;
        Assert.Equal((SearchRunStatus.Completed, (int?)written, (int?)1, written), (stored.Status, stored.Revision, stored.PagesNotRead, (await _cases.GetAsync(caseId, ct))!.CurrentRevision));
        Assert.Equal(new LatestSearch(run.SearchId, 1), (await _cases.GetAnalysisAsync(caseId, written, ct))!.Result.LatestSearch);
    }

    /// <summary>Its page store fails every submission.</summary>
    private CaseSearchJob Unsent(FakeSearch provider) =>
        new(new SearchService(_searches, NoWait, _clock, new GroundingSearch(provider, new PageReceiver(new ReadOnlyPages(), _clock), [Host], _clock)), new KeptPages(Pages(), NoWait, _clock),
            _cases, _caseService, new FakeCaseInputFiles(TxtCaseReader.ReadFiles));

    // The provider has answered and the page store fails: each query is asked once, the answer is kept, and the Case says the page
    // was not read.
    [Fact]
    public async Task A_submission_failing_after_the_provider_s_answer_repeats_no_query_and_is_said_as_not_read()
    {
        var ct = TestContext.Current.CancellationToken;
        var caseId = await CaseAsync(ct);
        var provider = new FakeSearch(_ => Results($"https://{Host}/s/1"));
        var searches = Unsent(provider);
        var run = (await searches.SubmitAsync(caseId, ct))!;

        Assert.Equal(2, (await _clock.PassUntilAsync(RunAsync(searches, run, ct))).Revision);

        var done = (await _searches.GetAsync(run.SearchId, ct))!;
        Assert.Equal((SearchRunStatus.Completed, (int?)1), (done.Status, done.PagesNotRead));
        Assert.Equal([("NOT_SUBMITTED", null), ("NOT_SUBMITTED", null)], done.Results!.Select(Outcome));
        Assert.Equal([1, 1], provider.Queries.GroupBy(q => q).Select(q => q.Count()));
        Assert.Equal(new LatestSearch(run.SearchId, 1), (await _cases.GetAnalysisAsync(caseId, 2, ct))!.Result.LatestSearch);
    }

    // A job held off past the transient bound (its host down) finds its page gone, another search's submit having run the bound:
    // no query is asked again, and the run ends with the page PAGE_NOT_READ and no status, its revision saying one page was not read.
    [Fact]
    public async Task A_page_past_the_transient_bound_ends_the_run_as_not_read_and_repeats_no_query()
    {
        var ct = TestContext.Current.CancellationToken;
        var caseId = await CaseAsync(ct);
        var url = $"https://{Host}/s/1";
        var inner = Pages();
        var provider = new FakeSearch(_ => Results(url));
        var searches = Job(_searches, new Waiting(inner), provider, [Host]);
        var run = (await searches.SubmitAsync(caseId, ct))!;
        await Assert.ThrowsAsync<PagesPendingException>(() => RunAsync(searches, run, ct));
        await FetchQueuedAsync(inner, url, ct);
        var asked = provider.Queries.Count;
        _clock.Advance(PageReceiver.TransientFor);
        await inner.SubmitAsync([$"https://{Host}/s/2"], transient: true, ct);

        Assert.Equal(2, (await RunAsync(searches, run, ct)).Revision);

        Assert.Equal(new LatestSearch(run.SearchId, 1), (await _cases.GetAnalysisAsync(caseId, 2, ct))!.Result.LatestSearch);
        var done = (await _searches.GetAsync(run.SearchId, ct))!;
        Assert.Equal((SearchRunStatus.Completed, ("KEPT", "PAGE_NOT_READ"), (PageStatus?)null, asked), (done.Status, Outcome(done.Results![0]), done.Results[0].PageStatus, provider.Queries.Count));
    }
}

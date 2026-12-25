using Aml.Core.Cases;
using Aml.Core.Cases.State;
using Aml.Core.PublicTextReading.Documents;
using Aml.Core.Search;
using Aml.Infra.Cases.Txt;
using Aml.Infra.PublicTextReading.Persistence;
using Aml.Infra.Search.Persistence;
using Aml.Services.Cases;
using Aml.Services.Cases.CaseJobs;
using Aml.Services.Jobs;
using Aml.Services.Ports;
using Aml.Services.PublicTextReading.Documents;
using Aml.Services.PublicTextReading.Stages;
using Aml.Services.Search;
using Dapper;

namespace Aml.Tests.Architecture.Cases;

[Architecture(typeof(CaseSearchJob))]
public sealed class SearchRetryTests : ServiceTestBase
{
    private const string Name = "司徒標記";
    private const string Host = "news.example.test";

    private readonly ManualTimeProvider _clock = new(T0);
    private readonly DocumentStore _documentStore;
    private readonly SearchStore _searches;
    private readonly Dictionary<string, string> _texts = new(StringComparer.Ordinal);

    public SearchRetryTests()
    {
        _documentStore = new DocumentStore(_db);
        _searches = new SearchStore(_db);
        _texts[$"https://{Host}/s/1"] = $"〔本報記者／臺北報導〕被告{Name}涉嫌詐欺，遭臺北地檢署提起公訴。";
    }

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

    private LocalDocuments Documents() =>
        new(_documentStore, (url, _) => Task.FromResult(_texts.TryGetValue(url.AbsoluteUri, out var text)
            ? new PageFetch(url.AbsoluteUri, "text/html", DocumentSnapshots.TextHash(text), "標題", text)
            : new PageFetch(url.AbsoluteUri, "text/html", null, null, null, DocumentProblems.RobotsDisallowed)), _clock);

    private CaseSearchJob Search(LocalDocuments documents, IWebSearch? search, params string[] allowed) => Search(documents, search, _cases, TxtCaseReader.ReadFiles, allowed);

    private CaseSearchJob Search(LocalDocuments documents, IWebSearch? search, ICaseStore cases, Func<IReadOnlyDictionary<string, string>, CaseInput> readCase, params string[] allowed) =>
        Job(_searches, documents, search, allowed, NoWait, cases, readCase);

    private static readonly SearchOptions NoWait = new() { DocumentWait = TimeSpan.Zero };

    private CaseSearchJob Job(ISearchStore store, IPublicDocuments documents, IWebSearch? provider, string[] allowed, SearchOptions? options = null,
        ICaseStore? cases = null, Func<IReadOnlyDictionary<string, string>, CaseInput>? readCase = null)
    {
        options ??= new SearchOptions();
        var search = provider is null ? null : new GroundingSearch(provider, new DocumentReceiver(_documentStore, _clock), allowed, _clock);
        return new(new SearchService(store, options, _clock, search), new HeldDocuments(documents, options, _clock), cases ?? _cases, _caseService,
            new FakeCaseInputFiles(readCase ?? TxtCaseReader.ReadFiles));
    }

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

    private JobDispatcher Worker(LocalDocuments documents, CaseSearchJob searches, int maxAttempts = 3) =>
        new(_jobs, new BatchOptions { MaxAttempts = maxAttempts, RetryDelay = TimeSpan.Zero }, _clock, new CaseAnalysisJob(_caseService, new TxtCaseReader()), documents.Fetcher, searches);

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

    [Fact]
    public async Task A_failed_query_is_retried_without_repeating_one_already_answered()
    {
        var ct = TestContext.Current.CancellationToken;
        var caseId = await CaseAsync(ct);
        var documents = Documents();
        var url = $"https://{Host}/s/1";
        var failures = 2;
        var provider = new FakeSearch(query => query.Contains("起訴", StringComparison.Ordinal) && failures-- > 0 ? throw new WebSearchUnavailableException("down") : Results(url));
        var searches = Job(_searches, documents, provider, [Host], NoWait);
        var run = (await searches.SubmitAsync(caseId, ct))!;

        await Assert.ThrowsAsync<WebSearchUnavailableException>(() => RunAsync(searches, run, ct));
        var stored = (await _searches.GetAsync(run.SearchId, ct))!;
        Assert.Equal((SearchRunStatus.Queued, null, 1, 1), (stored.Status, stored.SearchedAt, stored.Queries!.Count, stored.Results!.Count));
        await Assert.ThrowsAsync<WebSearchUnavailableException>(() => RunAsync(searches, run, ct));
        _clock.Advance(TimeSpan.FromMinutes(61));
        await Assert.ThrowsAsync<DocumentsPendingException>(() => RunAsync(searches, run, ct));
        Assert.Equal(_clock.GetUtcNow(), (await _searches.GetAsync(run.SearchId, ct))!.SearchedAt);
        await FetchQueuedAsync(documents, url, ct);

        Assert.Equal(2, (await RunAsync(searches, run, ct)).Revision);
        Assert.Equal([1, 3], provider.Queries.GroupBy(q => q).Select(q => q.Count()));
        Assert.Equal([(1, ("ALLOWED", "PINNED")), (2, ("DUPLICATE_URL", null))], (await _searches.GetAsync(run.SearchId, ct))!.Results!.Select(r => (r.Query, Outcome(r))));
    }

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
        var documents = Documents();
        var searches = Search(documents, provider, Host);
        var run = (await searches.SubmitAsync(caseId, ct))!;
        var worker = Worker(documents, searches, maxAttempts: 3);

        Assert.Equal(1, await worker.RunOnceAsync(ct));
        var first = Assert.Single((await Batches(_clock).GetAsync(run.BatchId, ct))!.Items);
        Assert.Equal((firstJob, firstCode, 1), (Aml.Core.SharedKernel.EnumCodes.Code(first.Status), first.ErrorCode, first.AttemptCount));

        var done = await RunUntilSettledAsync(worker, run.SearchId, ct);

        Assert.Equal((runStatus, runProblem), (Aml.Core.SharedKernel.EnumCodes.Code(done.Status), done.Problem));
        var job = Assert.Single((await Batches(_clock).GetAsync(run.BatchId, ct))!.Items);
        Assert.Equal((lastJob, attempts), (Aml.Core.SharedKernel.EnumCodes.Code(job.Status), job.AttemptCount));
    }

    [Fact]
    public async Task A_missing_stage_answer_defers_the_search_job_as_STAGE_NO_ANSWER()
    {
        var ct = TestContext.Current.CancellationToken;
        var caseId = await CaseAsync(ct);
        var documents = Documents();
        await ReadAsync(documents, $"https://{Host}/s/1", ct);
        var reads = 0;
        var searches = Search(documents, new FakeSearch(_ => Results($"https://{Host}/s/1")), _cases,
            files => ++reads == 1 ? TxtCaseReader.ReadFiles(files) : throw new StageAnswerMissingException(), Host);
        var run = (await searches.SubmitAsync(caseId, ct))!;
        var worker = Worker(documents, searches);

        Assert.Equal(2, await worker.RunOnceAsync(ct));

        var job = Assert.Single((await Batches(_clock).GetAsync(run.BatchId, ct))!.Items);
        Assert.Equal((JobStatus.Pending, "STAGE_NO_ANSWER", 1), (job.Status, job.ErrorCode, job.AttemptCount));
        Assert.Equal(SearchRunStatus.Waiting, (await _searches.GetAsync(run.SearchId, ct))!.Status);
    }

    [Fact]
    public async Task A_document_read_within_a_day_is_reused_without_a_fetch()
    {
        var ct = TestContext.Current.CancellationToken;
        var caseId = await CaseAsync(ct);
        var documents = Documents();
        var url = $"https://{Host}/s/1";
        var queued = await documents.SubmittedDocumentAsync(url, transient: false, ct);
        await documents.FetchAsync(new PageJob(queued.DocumentId, url), (await documents.StoredAsync(queued.DocumentId, ct)).JobId!, lastAttempt: true, () => Task.CompletedTask, ct);
        _clock.Advance(TimeSpan.FromHours(23));
        var searches = Search(documents, new FakeSearch(_ => Results(url)), Host);
        var run = (await searches.SubmitAsync(caseId, ct))!;

        Assert.Equal(2, await Worker(documents, searches).RunOnceAsync(ct));

        var done = (await _searches.GetAsync(run.SearchId, ct))!;
        Assert.Equal((SearchRunStatus.Completed, 2), (done.Status, done.Revision));
        await using var c = await _db.OpenAsync(ct);
        Assert.Equal(1, await c.QuerySingleAsync<int>("SELECT COUNT(*) FROM job WHERE job_type = 'FETCH_PAGE'"));
    }

    private static async Task ReadAsync(LocalDocuments documents, string url, CancellationToken ct)
    {
        var queued = await documents.SubmittedDocumentAsync(url, transient: false, ct);
        await documents.FetchAsync(new PageJob(queued.DocumentId, url), (await documents.StoredAsync(queued.DocumentId, ct)).JobId!, lastAttempt: true, () => Task.CompletedTask, ct);
    }

    private Task<(CaseId CaseId, int? Revision)> RunAsync(CaseSearchJob searches, SearchRun run, CancellationToken ct, Func<Task>? beforeWrite = null) =>
        _db.RunHeldAsync(searches, run, ct, beforeWrite);

    [Fact]
    public async Task An_attempt_that_lost_its_lease_sends_no_further_query()
    {
        var ct = TestContext.Current.CancellationToken;
        var caseId = await CaseAsync(ct);
        var provider = new FakeSearch(_ => Results($"https://{Host}/s/1"));
        var searches = Search(Documents(), provider, Host);
        var run = (await searches.SubmitAsync(caseId, ct))!;

        await Assert.ThrowsAsync<InvalidOperationException>(() => RunAsync(searches, run, ct, async () =>
        {
            if ((await _searches.GetAsync(run.SearchId, ct))!.Queries is { Count: 1 }) throw new InvalidOperationException("lease lost");
        }));

        Assert.Single(provider.Queries);
    }

    [Fact]
    public async Task An_attempt_paused_past_its_lease_does_not_write_over_the_run_another_completed()
    {
        var ct = TestContext.Current.CancellationToken;
        var caseId = await CaseAsync(ct);
        var documents = Documents();
        await ReadAsync(documents, $"https://{Host}/s/1", ct);
        var searches = Search(documents, new FakeSearch(_ => Results($"https://{Host}/s/1")), Host);
        var run = (await searches.SubmitAsync(caseId, ct))!;

        await Assert.ThrowsAsync<InvalidOperationException>(() => RunAsync(searches, run, ct,
            async () => Assert.Equal(2, (await _db.RunHeldAsync(searches, run, ct, owner: "another")).Revision)));

        var stored = (await _searches.GetAsync(run.SearchId, ct))!;
        Assert.Equal((SearchRunStatus.Completed, (int?)2, 2), (stored.Status, stored.Revision, (await _cases.GetAsync(caseId, ct))!.CurrentRevision));
    }

    [Fact]
    public async Task Two_runs_of_one_case_interleaved_both_pin_their_documents()
    {
        var ct = TestContext.Current.CancellationToken;
        var caseId = await CaseAsync(ct);
        _texts[$"https://{Host}/s/2"] = _texts[$"https://{Host}/s/1"];
        var documents = Documents();
        await ReadAsync(documents, $"https://{Host}/s/1", ct);
        await ReadAsync(documents, $"https://{Host}/s/2", ct);
        var a = Search(documents, new FakeSearch(_ => Results($"https://{Host}/s/1")), Host);
        var b = Search(documents, new FakeSearch(_ => Results($"https://{Host}/s/2")), Host);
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
        Assert.Equal(Enumerable.Range(1, 2).Select(i => DocumentSnapshots.FoundFileName(DocumentId.Of($"https://{Host}/s/{i}"))).Order(StringComparer.Ordinal),
            input.Keys.Where(DocumentSnapshots.IsFile).Order(StringComparer.Ordinal));
    }

    [Fact]
    public async Task A_revision_written_between_the_search_s_two_reads_is_kept_by_its_retry()
    {
        var ct = TestContext.Current.CancellationToken;
        var (caseId, changed, searches, run) = await SearchWithRevisionBetweenTheReadsAsync(ct);

        await Assert.ThrowsAsync<CaseInputSupersededException>(() => RunAsync(searches, run, ct));
        Assert.Equal(3, (await RunAsync(searches, run, ct)).Revision);

        var input = (await _cases.LatestInputAsync(caseId, ct))!;
        Assert.Equal((changed[ChangedProfile], true), (input[ChangedProfile], input.ContainsKey(DocumentSnapshots.FoundFileName(DocumentId.Of($"https://{Host}/s/1")))));
    }

    [Fact]
    public async Task A_superseded_search_job_on_its_last_attempt_is_deferred_and_later_completes_on_the_newest_input()
    {
        var ct = TestContext.Current.CancellationToken;
        var (caseId, changed, searches, run) = await SearchWithRevisionBetweenTheReadsAsync(ct);
        var worker = Worker(Documents(), searches, maxAttempts: 1);

        await worker.RunOnceAsync(ct);
        var deferred = Assert.Single((await Batches(_clock).GetAsync(run.BatchId, ct))!.Items);
        Assert.Equal((JobStatus.Pending, CaseDocumentReanalysis.InputSuperseded, 0, (int?)null),
            (deferred.Status, deferred.ErrorCode, deferred.AttemptCount, deferred.AnalysisRevision));

        await worker.RunOnceAsync(ct);
        var done = Assert.Single((await Batches(_clock).GetAsync(run.BatchId, ct))!.Items);
        var input = (await _cases.LatestInputAsync(caseId, ct))!;
        Assert.Equal((JobStatus.Succeeded, 1, (int?)3, changed[ChangedProfile], true),
            (done.Status, done.AttemptCount, done.AnalysisRevision, input[ChangedProfile], input.ContainsKey(DocumentSnapshots.FoundFileName(DocumentId.Of($"https://{Host}/s/1")))));
    }

    private static readonly string ChangedProfile = ListSearchFiles.FileName("90000188");

    private async Task<(CaseId CaseId, Dictionary<string, string> Changed, CaseSearchJob Searches, SearchRun Run)> SearchWithRevisionBetweenTheReadsAsync(CancellationToken ct)
    {
        const string id = "90000188";
        var files = ListSearchFiles.Case(Name, tableRows: [id]);
        files[ChangedProfile] = ListSearchFiles.Profile(id, [Name], []);
        var caseId = (await _caseService.CreateAsync("s-search", new TriggerEventId("e-search"), TxtCaseReader.ReadFiles(files), ct, files)).CaseId;
        var changed = new Dictionary<string, string>(files) { [ChangedProfile] = ListSearchFiles.Profile(id, [Name], [], dob: "1980/5") };
        var documents = Documents();
        await ReadAsync(documents, $"https://{Host}/s/1", ct);
        var store = new WriteBetweenTheReads(_cases);
        var searches = Search(documents, new FakeSearch(_ => Results($"https://{Host}/s/1")), store, TxtCaseReader.ReadFiles, Host);
        var run = (await searches.SubmitAsync(caseId, ct))!;
        store.Arm(async () => Assert.Equal(2, (await _caseService.ReanalyzeAsync(caseId, TxtCaseReader.ReadFiles(changed), ct, changed))!.CurrentRevision));
        return (caseId, changed, searches, run);
    }

    [Theory]
    [InlineData(-1, false)]
    [InlineData(0, true)]
    public async Task A_run_waits_for_its_documents_until_MaxWait_after_its_search(int secondsFromLimit, bool completes)
    {
        var ct = TestContext.Current.CancellationToken;
        var caseId = await CaseAsync(ct);
        _texts[$"https://{Host}/s/2"] = _texts[$"https://{Host}/s/1"];
        var documents = Documents();
        await ReadAsync(documents, $"https://{Host}/s/1", ct);
        var searches = Search(documents, new FakeSearch(_ => Results($"https://{Host}/s/1", $"https://{Host}/s/2")), Host);
        var run = (await searches.SubmitAsync(caseId, ct))!;
        await Assert.ThrowsAsync<DocumentsPendingException>(() => RunAsync(searches, run, ct));

        _clock.Advance(TimeSpan.FromMinutes(60) + TimeSpan.FromSeconds(secondsFromLimit));

        if (!completes)
        {
            await Assert.ThrowsAsync<DocumentsPendingException>(() => RunAsync(searches, run, ct));
            Assert.Equal(SearchRunStatus.Waiting, (await _searches.GetAsync(run.SearchId, ct))!.Status);
            return;
        }
        Assert.Equal(2, (await RunAsync(searches, run, ct)).Revision);
        var done = (await _searches.GetAsync(run.SearchId, ct))!;
        Assert.Equal([("ALLOWED", "PINNED"), ("ALLOWED", "DOCUMENT_NOT_SETTLED")], done.Results!.Take(2).Select(Outcome));
        Assert.Equal((SearchRunStatus.Completed, DocumentStatus.Pending), (done.Status, done.Results![1].DocumentStatus));
        var input = (await _cases.LatestInputAsync(caseId, ct))!;
        Assert.DoesNotContain(DocumentSnapshots.FoundFileName(done.Results[1].DocumentId!.Value), input.Keys);
    }

    [Fact]
    public async Task A_run_records_only_the_revision_it_wrote_itself()
    {
        var ct = TestContext.Current.CancellationToken;
        var caseId = await CaseAsync(ct);
        var documents = Documents();
        await ReadAsync(documents, $"https://{Host}/s/1", ct);
        var searches = Search(documents, new FakeSearch(_ => Results($"https://{Host}/s/1")), Host);
        var first = (await searches.SubmitAsync(caseId, ct))!;
        Assert.Equal(2, (await RunAsync(searches, first, ct)).Revision);
        var stored = (await _cases.LatestInputAsync(caseId, ct))!;
        Assert.Equal(3, (await _caseService.ReanalyzeAsync(caseId, TxtCaseReader.ReadFiles(stored), ct, stored))!.CurrentRevision);

        await StoppedBeforeCompletionAsync(first, ct);
        Assert.Equal(2, (await RunAsync(searches, first, ct)).Revision);
        var second = (await searches.SubmitAsync(caseId, ct))!;
        Assert.Null((await RunAsync(searches, second, ct)).Revision);

        Assert.Equal((SearchRunStatus.Completed, (int?)2), ((await _searches.GetAsync(first.SearchId, ct))!.Status, (await _searches.GetAsync(first.SearchId, ct))!.Revision));
        Assert.Equal(("PINNED", (int?)null), (Outcome((await _searches.GetAsync(second.SearchId, ct))!.Results![0]).Use, (await _searches.GetAsync(second.SearchId, ct))!.Revision));
        Assert.Equal(3, (await _cases.GetAsync(caseId, ct))!.CurrentRevision);
        Assert.Equal(first.SearchId, DocumentSnapshots.SearchId((await _cases.LatestInputAsync(caseId, ct))![DocumentSnapshots.FoundFileName(DocumentId.Of($"https://{Host}/s/1"))]));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_search_job_failing_between_its_revision_and_its_run_writes_one_revision(bool documentChanged)
    {
        var ct = TestContext.Current.CancellationToken;
        var caseId = await CaseAsync(ct);
        var documents = Documents();
        var url = $"https://{Host}/s/1";
        await ReadAsync(documents, url, ct);
        var store = new CompletionFailsOnce(_searches);
        var searches = Job(store, documents, new FakeSearch(_ => Results(url)), [Host], NoWait);
        var run = (await searches.SubmitAsync(caseId, ct))!;
        var worker = Worker(documents, searches);

        await worker.RunOnceAsync(ct);
        Assert.Equal((2, SearchRunStatus.Waiting), ((await _cases.GetAsync(caseId, ct))!.CurrentRevision, (await _searches.GetAsync(run.SearchId, ct))!.Status));
        if (documentChanged)
        {
            await using var c = await _db.OpenAsync(ct);
            Assert.Equal(1, await c.ExecuteAsync("UPDATE document SET title = '另一標題' WHERE document_id = @documentId", new { documentId = DocumentId.Of(url).ToString() }));
        }
        var done = await RunUntilSettledAsync(worker, run.SearchId, ct);

        var job = Assert.Single((await Batches(_clock).GetAsync(run.BatchId, ct))!.Items);
        Assert.Equal((SearchRunStatus.Completed, (int?)2, 2, JobStatus.Succeeded, (int?)2),
            (done.Status, done.Revision, (await _cases.GetAsync(caseId, ct))!.CurrentRevision, job.Status, job.AnalysisRevision));
    }

    [Fact]
    public async Task A_found_file_naming_no_run_is_not_taken_for_the_retry_s_own()
    {
        var ct = TestContext.Current.CancellationToken;
        var caseId = await CaseAsync(ct);
        var documents = Documents();
        await ReadAsync(documents, $"https://{Host}/s/1", ct);
        var searches = Search(documents, new FakeSearch(_ => Results($"https://{Host}/s/1")), Host);
        Assert.Equal(2, (await RunAsync(searches, (await searches.SubmitAsync(caseId, ct))!, ct)).Revision);
        var name = DocumentSnapshots.FoundFileName(DocumentId.Of($"https://{Host}/s/1"));
        var stored = new Dictionary<string, string>((await _cases.LatestInputAsync(caseId, ct))!);
        stored[name] = DocumentSnapshots.Write(DocumentSnapshots.Read(stored[name]));
        Assert.Equal(3, (await _caseService.ReanalyzeAsync(caseId, TxtCaseReader.ReadFiles(stored), ct, stored))!.CurrentRevision);
        var run = (await searches.SubmitAsync(caseId, ct))!;
        Assert.Null((await RunAsync(searches, run, ct)).Revision);

        await StoppedBeforeCompletionAsync(run, ct);
        Assert.Null((await RunAsync(searches, run, ct)).Revision);

        Assert.Equal((SearchRunStatus.Completed, (int?)null, 3), ((await _searches.GetAsync(run.SearchId, ct))!.Status, (await _searches.GetAsync(run.SearchId, ct))!.Revision,
            (await _cases.GetAsync(caseId, ct))!.CurrentRevision));
        Assert.Null(DocumentSnapshots.SearchId((await _cases.LatestInputAsync(caseId, ct))![name]));
    }

    private async Task StoppedBeforeCompletionAsync(SearchRun run, CancellationToken ct) =>
        Assert.True(await _searches.SaveAsync((await _searches.GetAsync(run.SearchId, ct))! with { Status = SearchRunStatus.Waiting, Revision = null, CompletedAt = null }, SearchAttempts.Owner, ct));

    private async Task<int> ReanalyseWithoutFoundFilesAsync(CaseService analyses, CaseId caseId, CancellationToken ct)
    {
        var files = (await _cases.LatestInputAsync(caseId, ct))!.Where(f => !DocumentSnapshots.IsFound(f.Key)).ToDictionary();
        return (await analyses.ReanalyzeAsync(caseId, TxtCaseReader.ReadFiles(files), ct, files))!.CurrentRevision;
    }

    [Fact]
    public async Task A_retry_past_two_replaced_inputs_records_the_revision_it_wrote()
    {
        var ct = TestContext.Current.CancellationToken;
        var caseId = await CaseAsync(ct);
        var documents = Documents();
        await ReadAsync(documents, $"https://{Host}/s/1", ct);
        var searches = Search(documents, new FakeSearch(_ => Results($"https://{Host}/s/1")), Host);
        var run = (await searches.SubmitAsync(caseId, ct))!;
        Assert.Equal(2, (await RunAsync(searches, run, ct)).Revision);
        await StoppedBeforeCompletionAsync(run, ct);
        Assert.Equal(3, await ReanalyseWithoutFoundFilesAsync(_caseService, caseId, ct));
        Assert.Equal(4, await ReanalyseWithoutFoundFilesAsync(_caseService, caseId, ct));

        Assert.Equal(2, (await RunAsync(searches, run, ct)).Revision);

        Assert.Equal((SearchRunStatus.Completed, (int?)2, 4), ((await _searches.GetAsync(run.SearchId, ct))!.Status, (await _searches.GetAsync(run.SearchId, ct))!.Revision,
            (await _cases.GetAsync(caseId, ct))!.CurrentRevision));
    }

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

    private async Task ChangeDocumentAsync(string url, CancellationToken ct)
    {
        await using var c = await _db.OpenAsync(ct);
        Assert.Equal(1, await c.ExecuteAsync("UPDATE document SET title = '另一標題' WHERE document_id = @documentId", new { documentId = DocumentId.Of(url).ToString() }));
    }

    [Fact]
    public async Task Another_run_s_file_of_the_same_name_is_not_taken_for_the_retry_s_own()
    {
        var ct = TestContext.Current.CancellationToken;
        var caseId = await CaseAsync(ct);
        var documents = Documents();
        await ReadAsync(documents, $"https://{Host}/s/1", ct);
        var searches = Search(documents, new FakeSearch(_ => Results($"https://{Host}/s/1")), Host);
        var a = (await searches.SubmitAsync(caseId, ct))!;
        await Assert.ThrowsAsync<IOException>(() => RunAsync(searches, a, ct, FailsAfterIntent(a, ct)));
        var b = (await searches.SubmitAsync(caseId, ct))!;
        Assert.Equal(2, (await RunAsync(searches, b, ct)).Revision);

        Assert.Null((await RunAsync(searches, a, ct)).Revision);

        Assert.Equal(((int?)null, (int?)2, 2), ((await _searches.GetAsync(a.SearchId, ct))!.Revision, (await _searches.GetAsync(b.SearchId, ct))!.Revision,
            (await _cases.GetAsync(caseId, ct))!.CurrentRevision));
    }

    [Fact]
    public async Task A_retry_past_a_replaced_input_with_its_document_changed_records_the_revision_it_wrote()
    {
        var ct = TestContext.Current.CancellationToken;
        var caseId = await CaseAsync(ct);
        var documents = Documents();
        var url = $"https://{Host}/s/1";
        await ReadAsync(documents, url, ct);
        var searches = Search(documents, new FakeSearch(_ => Results(url)), Host);
        var run = (await searches.SubmitAsync(caseId, ct))!;
        Assert.Equal(2, (await RunAsync(searches, run, ct)).Revision);
        await StoppedBeforeCompletionAsync(run, ct);
        Assert.Equal(3, await ReanalyseWithoutFoundFilesAsync(_caseService, caseId, ct));
        await ChangeDocumentAsync(url, ct);

        Assert.Equal(2, (await RunAsync(searches, run, ct)).Revision);

        Assert.Equal(3, (await _cases.GetAsync(caseId, ct))!.CurrentRevision);
    }

    [Fact]
    public async Task A_retry_after_its_announced_write_failed_writes_one_revision()
    {
        var ct = TestContext.Current.CancellationToken;
        var caseId = await CaseAsync(ct);
        var documents = Documents();
        await ReadAsync(documents, $"https://{Host}/s/1", ct);
        var searches = Search(documents, new FakeSearch(_ => Results($"https://{Host}/s/1")), Host);
        var run = (await searches.SubmitAsync(caseId, ct))!;
        await Assert.ThrowsAsync<IOException>(() => RunAsync(searches, run, ct, FailsAfterIntent(run, ct)));
        Assert.Equal(1, (await _cases.GetAsync(caseId, ct))!.CurrentRevision);

        Assert.Equal(2, (await RunAsync(searches, run, ct)).Revision);

        Assert.Equal(((int?)2, 2, 1), ((await _searches.GetAsync(run.SearchId, ct))!.Revision, (await _cases.GetAsync(caseId, ct))!.CurrentRevision,
            (await _searches.GetIntentAsync(run.SearchId, ct))!.BasisRevision));
    }

    [Fact]
    public async Task A_rerun_from_dead_letter_after_its_write_records_that_revision()
    {
        var ct = TestContext.Current.CancellationToken;
        var caseId = await CaseAsync(ct);
        var documents = Documents();
        var url = $"https://{Host}/s/1";
        await ReadAsync(documents, url, ct);
        var searches = Job(new CompletionFailsOnce(_searches), documents, new FakeSearch(_ => Results(url)), [Host], NoWait);
        var run = (await searches.SubmitAsync(caseId, ct))!;
        var worker = Worker(documents, searches, maxAttempts: 1);
        await worker.RunOnceAsync(ct);
        Assert.Equal((SearchRunStatus.Failed, 2), ((await _searches.GetAsync(run.SearchId, ct))!.Status, (await _cases.GetAsync(caseId, ct))!.CurrentRevision));
        Assert.Equal(3, await ReanalyseWithoutFoundFilesAsync(_caseService, caseId, ct));
        await ChangeDocumentAsync(url, ct);

        Assert.Equal(1, await Batches(_clock).RerunAsync(run.BatchId, ct));
        var done = await RunUntilSettledAsync(worker, run.SearchId, ct);

        Assert.Equal((SearchRunStatus.Completed, (int?)2, 3), (done.Status, done.Revision, (await _cases.GetAsync(caseId, ct))!.CurrentRevision));
    }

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

    private static async Task FetchQueuedAsync(LocalDocuments documents, string url, CancellationToken ct)
    {
        var queued = (await documents.GetAsync(DocumentId.Of(url), ct))!;
        Assert.Equal(DocumentStatus.Pending, queued.Status);
        await documents.FetchAsync(new PageJob(queued.DocumentId, url), (await documents.StoredAsync(queued.DocumentId, ct)).JobId!, lastAttempt: true, () => Task.CompletedTask, ct);
    }

    private sealed class Waiting(LocalDocuments inner) : IPublicDocuments
    {
        public Func<Task>? DuringWait { get; set; }
        public List<TimeSpan> Waits { get; } = [];

        public Task<IReadOnlyList<DocumentReceipt>> SubmitAsync(IReadOnlyList<string> canonicalUrls, CancellationToken ct) => inner.SubmitAsync(canonicalUrls, ct);
        public Task<DocumentRecord?> GetAsync(DocumentId documentId, CancellationToken ct) => inner.GetAsync(documentId, ct);

        public async IAsyncEnumerable<SettledDocument> GetAllAsync(IReadOnlyList<DocumentId> documentIds, TimeSpan wait,
            [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken ct)
        {
            Waits.Add(wait);
            if (DuringWait is { } settle) await settle();
            await foreach (var document in inner.GetAllAsync(documentIds, TimeSpan.Zero, ct)) yield return document;
        }
    }

    private CaseSearchJob WaitingSearch(Waiting documents, params string[] urls) =>
        Job(_searches, documents, new FakeSearch(_ => Results(urls)), [Host]);

    [Fact]
    public async Task A_run_whose_documents_settle_within_the_wait_completes_in_one_attempt()
    {
        var ct = TestContext.Current.CancellationToken;
        var caseId = await CaseAsync(ct);
        var url = $"https://{Host}/s/1";
        var inner = Documents();
        var documents = new Waiting(inner) { DuringWait = () => FetchQueuedAsync(inner, url, ct) };
        var searches = WaitingSearch(documents, url);
        var run = (await searches.SubmitAsync(caseId, ct))!;

        Assert.Equal(2, (await RunAsync(searches, run, ct)).Revision);

        Assert.Equal([TimeSpan.FromSeconds(30)], documents.Waits);
        Assert.Equal(("ALLOWED", "PINNED"), Outcome((await _searches.GetAsync(run.SearchId, ct))!.Results![0]));
    }

    [Fact]
    public async Task Past_the_run_s_wait_the_attempt_asks_for_its_documents_with_no_wait()
    {
        var ct = TestContext.Current.CancellationToken;
        var caseId = await CaseAsync(ct);
        var documents = new Waiting(Documents());
        var searches = WaitingSearch(documents, $"https://{Host}/s/1");
        var run = (await searches.SubmitAsync(caseId, ct))!;
        await Assert.ThrowsAsync<DocumentsPendingException>(() => RunAsync(searches, run, ct));
        _clock.Advance(TimeSpan.FromMinutes(60));

        await RunAsync(searches, run, ct);

        Assert.Equal([TimeSpan.FromSeconds(30), TimeSpan.Zero], documents.Waits);
        Assert.Equal(("ALLOWED", "DOCUMENT_NOT_SETTLED"), Outcome((await _searches.GetAsync(run.SearchId, ct))!.Results![0]));
    }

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
        var documents = Documents();
        await ReadAsync(documents, $"https://{Host}/s/1", ct);
        var searches = Search(documents, new FakeSearch(_ => Results($"https://{Host}/s/1")), Host);
        var run = (await searches.SubmitAsync(caseId, ct))!;
        var ended = 0;

        await Assert.ThrowsAsync<CaseInputSupersededException>(() => RunAsync(searches, run, ct, async () =>
        {
            if (await _searches.GetIntentAsync(run.SearchId, ct) is null || ended++ > 0) return;
            await using (var c = await _db.OpenAsync(ct)) await c.ExecuteAsync("DELETE FROM document");
            Assert.Equal(written, (await _db.RunHeldAsync(searches, run, ct, owner: "another")).Revision);
        }));

        var stored = (await _searches.GetAsync(run.SearchId, ct))!;
        Assert.Equal((SearchRunStatus.Completed, (int?)written, (int?)1, written), (stored.Status, stored.Revision, stored.DocumentsNotRead, (await _cases.GetAsync(caseId, ct))!.CurrentRevision));
        Assert.Equal(new LatestSearch(run.SearchId, 1), (await _cases.GetAnalysisAsync(caseId, written, ct))!.Result.LatestSearch);
    }

    private CaseSearchJob Unsent(FakeSearch provider) =>
        new(new SearchService(_searches, NoWait, _clock, new GroundingSearch(provider, new DocumentReceiver(new ReadOnlyDocuments(), _clock), [Host], _clock)), new HeldDocuments(Documents(), NoWait, _clock),
            _cases, _caseService, new FakeCaseInputFiles(TxtCaseReader.ReadFiles));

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
        Assert.Equal((SearchRunStatus.Completed, (int?)1), (done.Status, done.DocumentsNotRead));
        Assert.Equal([("NOT_SUBMITTED", null), ("NOT_SUBMITTED", null)], done.Results!.Select(Outcome));
        Assert.Equal([1, 1], provider.Queries.GroupBy(q => q).Select(q => q.Count()));
        Assert.Equal(new LatestSearch(run.SearchId, 1), (await _cases.GetAnalysisAsync(caseId, 2, ct))!.Result.LatestSearch);
    }

    [Fact]
    public async Task A_document_past_the_transient_bound_ends_the_run_as_not_read_and_repeats_no_query()
    {
        var ct = TestContext.Current.CancellationToken;
        var caseId = await CaseAsync(ct);
        var url = $"https://{Host}/s/1";
        var inner = Documents();
        var provider = new FakeSearch(_ => Results(url));
        var searches = Job(_searches, new Waiting(inner), provider, [Host]);
        var run = (await searches.SubmitAsync(caseId, ct))!;
        await Assert.ThrowsAsync<DocumentsPendingException>(() => RunAsync(searches, run, ct));
        await FetchQueuedAsync(inner, url, ct);
        var asked = provider.Queries.Count;
        _clock.Advance(DocumentReceiver.TransientFor);
        await inner.SubmitAsync([$"https://{Host}/s/2"], transient: true, ct);

        Assert.Equal(2, (await RunAsync(searches, run, ct)).Revision);

        Assert.Equal(new LatestSearch(run.SearchId, 1), (await _cases.GetAnalysisAsync(caseId, 2, ct))!.Result.LatestSearch);
        var done = (await _searches.GetAsync(run.SearchId, ct))!;
        Assert.Equal((SearchRunStatus.Completed, ("ALLOWED", "DOCUMENT_NOT_READ"), (DocumentStatus?)null, asked), (done.Status, Outcome(done.Results![0]), done.Results[0].DocumentStatus, provider.Queries.Count));
    }
}

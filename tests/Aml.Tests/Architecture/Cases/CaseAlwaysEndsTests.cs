using Aml.Core.Cases;
using Aml.Core.Cases.State;
using Aml.Core.PublicTextReading.Documents;
using Aml.Core.Search;
using Aml.Core.SharedKernel;
using Aml.Infra.Cases.Persistence;
using Aml.Infra.Cases.Txt;
using Aml.Services.Cases;
using Aml.Services.Cases.CaseJobs;
using Aml.Services.Jobs;
using Aml.Services.Ports;

namespace Aml.Tests.Architecture.Cases;

[Architecture(typeof(CaseSearchJob), typeof(StoredCases))]
public sealed class CaseAlwaysEndsTests : SearchJobTestBase
{
    private const string NoLookup = "Judgments SOURCE_NOT_CONFIGURED";

    private static readonly CaseWorkflow Searching = new(LooksUpJudgments: false, SearchesWeb: true);

    private readonly StoredCases _searching;
    private Exception? _failure;
    private Func<string, bool> _fails = _ => true;

    public CaseAlwaysEndsTests()
    {
        _searching = new(_cases, new JudgmentLookupStore(_db), _searches, Searching);
    }

    private static Exception Fault(string failure) => failure switch
    {
        "PROVIDER_NOT_ANSWERING" => new WebSearchUnavailableException("Gemini answered 503."),
        "quota spent for half an hour" => new WebSearchQuotaSpentException("Gemini answered 429.", TimeSpan.FromMinutes(30)),
        "quota spent for a day" => new WebSearchQuotaSpentException("Gemini answered 429.", TimeSpan.FromDays(1)),
        "PLATFORM_NOT_ANSWERING" => new PlatformUnavailableException("The platform answered 503."),
        "PROVIDER_FAULT" => new WebSearchProviderFaultException("Gemini refused this host's request with 403."),
        "PROVIDER_REFUSED" => new WebSearchRejectedException("Gemini refused the query with 400."),
        _ => new PlatformRequestRejectedException("The platform refused the request with 400."),
    };

    private FakeWebSearch Provider(string failure)
    {
        _failure = Fault(failure);
        return new(query => _failure is { } e && _fails(query) ? throw e : FakeWebSearch.Results(Page));
    }

    private async Task<SearchRun> OpenAsync(SearchRuns searches)
    {
        var files = ListSearchFiles.Case(Name, tableRows: ["7001"]);
        files[ListSearchFiles.FileName("7001")] = ListSearchFiles.Profile("7001", [Name], [], dob: "1981/5/20");
        var opened = await _caseService.CreateAsync("s-ends", new TriggerEventId("e-ends"), TxtCaseReader.ReadFiles(files), Ct, files);
        return (await searches.SubmitAsync(opened.CaseId, Ct))!;
    }

    private async Task<string> ProgressAsync(SearchRun run)
    {
        var progress = (await _searching.GetSummaryAsync(run.CaseId, Ct))!.Progress!;
        return $"{progress.State} {progress.Step}: {string.Join(", ", (progress.NotChecked ?? []).Select(n => $"{n.Source} {n.Reason}"))}";
    }

    private async Task<IReadOnlyList<SearchQueryOutcome>?> NotAskedAsync(SearchRun run, int revision) =>
        (await _cases.GetAnalysisAsync(run.CaseId, revision, Ct))!.Result.LatestSearch!.NotAsked;

    [Theory]
    [InlineData("PROVIDER_NOT_ANSWERING")]
    [InlineData("PLATFORM_NOT_ANSWERING")]
    [InlineData("PROVIDER_FAULT")]
    public async Task A_source_back_within_the_wait_is_asked_and_no_attempt_was_spent(string failure)
    {
        var searches = Job(new(Provider(failure)));
        var run = await OpenAsync(searches);
        var worker = Worker(searches, maxAttempts: 1);
        _clock.Advance(TimeSpan.FromMinutes(4));
        await worker.RunOnceAsync(Ct);
        Assert.Equal("Running SearchWeb: ", await ProgressAsync(run));

        _failure = null;
        _clock.Advance(TimeSpan.FromMinutes(2) - TimeSpan.FromSeconds(1));
        Assert.Equal(0, await worker.RunOnceAsync(Ct));
        _clock.Advance(TimeSpan.FromSeconds(1));
        var done = await RunUntilSettledAsync(worker, run);

        Assert.Equal((SearchRunStatus.Completed, (int?)2, null), (done.Status, done.Revision, done.NotAsked()));
        Assert.Equal($"Finished LeftToReviewer: {NoLookup}", await ProgressAsync(run));
    }

    [Theory]
    [InlineData("PROVIDER_NOT_ANSWERING", "搜尋服務未回應")]
    [InlineData("PLATFORM_NOT_ANSWERING", "公開資料平台未回應")]
    [InlineData("PROVIDER_FAULT", "搜尋服務拒絕本主機")]
    public async Task A_source_away_past_the_wait_is_recorded_as_not_asked_and_the_case_ends(string failure, string said)
    {
        var provider = Provider(failure);
        var searches = Job(new(provider));
        var run = await OpenAsync(searches);
        _clock.Advance(TimeSpan.FromHours(4));

        var done = await RunUntilSettledAsync(Worker(searches), run);

        Assert.Equal((SearchRunStatus.Completed, (int?)2, 1), (done.Status, done.Revision, provider.Queries.Count));
        Assert.Equal([failure], done.Queries!.Select(q => EnumCodes.Code(q.Outcome)).Distinct());
        Assert.Equal($"Finished LeftToReviewer: {NoLookup}, WebSearch {failure}", await ProgressAsync(run));
        Assert.EndsWith($"網頁搜尋不完整，不得視為查無相關網頁（{said}）", (await _searching.GetSummaryAsync(run.CaseId, Ct))!.Conclusion, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("quota spent for half an hour", 30, true, "")]
    [InlineData("quota spent for a day", 240, false, ", WebSearch PROVIDER_NOT_ANSWERING")]
    public async Task A_spent_quota_is_asked_again_when_the_provider_said_or_at_the_bound_and_spends_no_attempt(string failure, int minutes, bool back, string notChecked)
    {
        var provider = Provider(failure);
        var searches = Job(new(provider));
        var run = await OpenAsync(searches);
        var worker = Worker(searches, maxAttempts: 1);
        await worker.RunOnceAsync(Ct);
        Assert.Equal((JobStatus.Pending, "EXCEPTION:WebSearchQuotaSpentException", 0), (await JobOfAsync(run) is var job ? (job.Status, job.ErrorCode, job.AttemptCount) : default));

        _clock.Advance(TimeSpan.FromMinutes(minutes) - TimeSpan.FromSeconds(1));
        Assert.Equal(0, await worker.RunOnceAsync(Ct));
        if (back) _failure = null;
        _clock.Advance(TimeSpan.FromSeconds(1));
        await worker.RunOnceAsync(Ct);

        Assert.Equal(back ? 3 : 2, provider.Queries.Count);
        Assert.Equal(SearchRunStatus.Completed, (await RunUntilSettledAsync(worker, run)).Status);
        Assert.Equal($"Finished LeftToReviewer: {NoLookup}{notChecked}", await ProgressAsync(run));
    }

    [Fact]
    public async Task A_search_partly_answered_goes_on_after_its_last_attempt_with_what_was_found()
    {
        var provider = Provider("PROVIDER_NOT_ANSWERING");
        _fails = query => query.Contains("起訴", StringComparison.Ordinal);
        var searches = Job(new(provider));
        var run = await OpenAsync(searches);

        var done = await RunUntilSettledAsync(Worker(searches), run);

        Assert.Equal((SearchRunStatus.Completed, (int?)2, T0), (done.Status, done.Revision, done.SearchedAt));
        Assert.Equal([1, 3], provider.Queries.GroupBy(q => q).Select(q => q.Count()));
        Assert.Equal([SearchQueryOutcome.ProviderNotAnswering], await NotAskedAsync(run, 2));
        Assert.True((await _cases.LatestInputAsync(run.CaseId, Ct))!.ContainsKey(FoundFile(Page)));
    }

    [Fact]
    public async Task A_refused_query_is_recorded_and_the_others_are_still_asked()
    {
        var provider = Provider("PROVIDER_REFUSED");
        _fails = query => !query.Contains("起訴", StringComparison.Ordinal);
        var searches = Job(new(provider));
        var run = await OpenAsync(searches);

        var done = await RunUntilSettledAsync(Worker(searches), run);

        Assert.Equal([SearchQueryOutcome.ProviderRefused, SearchQueryOutcome.Sent], done.Queries!.Select(q => q.Outcome));
        Assert.Equal((SearchRunStatus.Completed, 2, JobStatus.Succeeded), (done.Status, provider.Queries.Count, (await JobOfAsync(run)).Status));
        Assert.Equal([SearchQueryOutcome.ProviderRefused], await NotAskedAsync(run, done.Revision!.Value));
    }

    [Fact]
    public async Task A_dead_lettered_search_ends_the_case_with_its_reason_and_two_resumes_at_once_queue_it_once()
    {
        var searches = Job(new(Provider("refused request")));
        var run = await OpenAsync(searches);
        _clock.Advance(TimeSpan.FromMinutes(1));

        await RunUntilSettledAsync(Worker(searches), run);

        Assert.Equal($"Finished SearchWeb: {NoLookup}, WebSearch EXCEPTION:PlatformRequestRejectedException", await ProgressAsync(run));
        Assert.Equal((T0.AddMinutes(1), 1), ((await _searching.GetDetailAsync(run.CaseId, Ct))!.Progress.Since, await RevisionAsync(run.CaseId)));

        var resumed = await Task.WhenAll(Enumerable.Range(0, 2).Select(_ => Task.Run(() => Intake(Searching).ResumeAsync(run.CaseId, Ct), Ct)));

        Assert.Equal([false, true], resumed.Select(r => r!.Value.Queued).Order());
        Assert.Equal("Running SearchWeb: ", await ProgressAsync(run));
        Assert.Single(await _db.JobsAsync(Ct), job => job.Status == JobStatus.Pending);
    }

    [Fact]
    public async Task A_resume_asks_a_source_given_up_as_a_new_run_and_one_not_configured_is_nothing_to_resume()
    {
        var searches = Job(new(Provider("PROVIDER_NOT_ANSWERING")));
        var run = await OpenAsync(searches);
        _clock.Advance(TimeSpan.FromHours(4));
        await RunUntilSettledAsync(Worker(searches), run);
        Assert.False((await Intake(CaseWorkflow.NoSources).ResumeAsync(run.CaseId, Ct))!.Value.Queued);
        _failure = null;

        Assert.True((await Intake(Searching).ResumeAsync(run.CaseId, Ct))!.Value.Queued);
        await new JobDispatcher(_jobs, new BatchOptions(), _clock, TestCases.AnalysisJob(_db, _caseService)).RunOnceAsync(Ct);

        var asked = (await _cases.GetAnalysisAsync(run.CaseId, 3, Ct))!;
        Assert.Equal((null, CaseStep.SearchWeb), (asked.Result.LatestSearch, Searching.StepAfter(asked)));
    }

    [Fact]
    public async Task A_later_search_that_asked_nothing_leaves_the_earlier_one_standing()
    {
        var searches = Job(new(Provider("PROVIDER_NOT_ANSWERING")));
        _failure = null;
        var first = await OpenAsync(searches);
        await RunUntilSettledAsync(Worker(searches), first);
        _failure = Fault("PROVIDER_NOT_ANSWERING");
        var later = (await searches.SubmitAsync(first.CaseId, Ct))!;
        _clock.Advance(TimeSpan.FromHours(4));

        var done = await RunUntilSettledAsync(Worker(searches), later);

        Assert.Equal((SearchRunStatus.Completed, null, 2), (done.Status, done.Revision, await RevisionAsync(first.CaseId)));
        Assert.Null(await NotAskedAsync(first, 2));
    }

    private sealed class PlatformAway : IPublicDocuments
    {
        public Task<IReadOnlyList<DocumentReceipt>> SubmitAsync(IReadOnlyList<string> canonicalUrls, CancellationToken ct) => throw new NotSupportedException();

        public IAsyncEnumerable<SettledDocument> GetAllAsync(IReadOnlyList<DocumentId> documentIds, TimeSpan wait, CancellationToken ct) =>
            throw new PlatformUnavailableException("The platform is down.");
    }

    [Fact]
    public async Task Pages_whose_platform_is_away_wait_like_pages_still_being_read_and_the_case_ends()
    {
        var searches = Job(new(FakeWebSearch.Finding(Page)) { Documents = new PlatformAway() });
        var run = await OpenAsync(searches);
        var worker = Worker(searches, maxAttempts: 1);
        for (var round = 0; round < 3; round++) await worker.RunOnceAsync(Ct);
        Assert.Equal((JobStatus.Pending, "SEARCH_DOCUMENTS_PENDING"), (await JobOfAsync(run) is var waiting ? (waiting.Status, waiting.ErrorCode) : default));

        _clock.Advance(TimeSpan.FromMinutes(60));
        var done = await RunUntilSettledAsync(worker, run);

        Assert.Equal((SearchRunStatus.Completed, (int?)1), (done.Status, done.DocumentsNotRead));
        Assert.Equal($"Finished LeftToReviewer: {NoLookup}, WebSearch DOCUMENT_NOT_READ", await ProgressAsync(run));
    }
}

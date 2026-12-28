using Aml.Core.Cases;
using Aml.Core.Cases.State;
using Aml.Core.PartiesAndLists.Retrieval;
using Aml.Core.PublicTextReading.Documents;
using Aml.Core.Search;
using Aml.Infra.Cases.Txt;
using Aml.Services.Cases.CaseJobs;
using Aml.Services.Ports;
using Aml.Services.PublicTextReading.Documents;

namespace Aml.Tests.Integration.Cases;

[Integration(typeof(CaseSearchJob))]
public sealed class SearchTests : SearchJobTestBase
{
    private sealed class FakeJudge : IPageJudge
    {
        public string Version => "fake";

        public Task<PageJudgeAnswer?> JudgeAsync(string text, TimeSpan timeout, CancellationToken ct) =>
            Task.FromResult<PageJudgeAnswer?>(new(text.Contains("天氣", StringComparison.Ordinal) ? PageCategory.None : PageCategory.Crime, false, []));
    }

    [Fact]
    public async Task A_search_run_goes_from_queued_to_waiting_for_its_pages_to_a_new_revision_with_the_found_page()
    {
        var caseId = await CaseAsync();
        var observed = new List<(SearchId SearchId, SearchRunStatus Status, int Sent, int Kept)>();
        var provider = FakeWebSearch.Finding(Page, "https://blog.example.org/x");
        var searches = Job(new(provider) { Observe = p => observed.Add((p.SearchId, p.Status, p.QueriesSent, p.PagesAllowed)) });
        var run = (await searches.SubmitAsync(caseId, Ct))!;
        Assert.Equal((SearchRunStatus.Queued, caseId), (run.Status, run.CaseId));

        var worker = Worker(searches);
        Assert.Equal(1, await worker.RunOnceAsync(Ct));
        Assert.Equal([$"\"{Name}\" (詐欺 OR 洗錢 OR 貪污 OR 賄賂 OR 背信)", $"\"{Name}\" (起訴 OR 判決 OR 通緝 OR 羈押 OR 地檢署)"], provider.Queries);
        await AssertWaitingAsync(run);

        var done = await RunUntilSettledAsync(worker, run);
        Assert.Equal((SearchRunStatus.Completed, 2, (string?)null), (done.Status, done.Revision, done.Problem));
        Assert.Equal([("ALLOWED", "PINNED"), ("NOT_ALLOWED", null), ("DUPLICATE_URL", null), ("NOT_ALLOWED", null)], done.Results!.Select(Outcome));
        Assert.Equal(DocumentStatus.Read, done.Results![0].DocumentStatus);
        var job = await JobOfAsync(run);
        Assert.Equal((JobStatus.Succeeded, (CaseId?)caseId, 2, 1), (job.Status, job.CaseId, job.AnalysisRevision, job.AttemptCount));
        await AssertFoundPersonIsAHitAsync(caseId);
        await AssertTheFoundPageIsNotKeptAsync();
        Assert.Equal([(run.SearchId, SearchRunStatus.Queued, 0, 0), (run.SearchId, SearchRunStatus.Waiting, 2, 1), (run.SearchId, SearchRunStatus.Completed, 2, 1)], observed);
    }

    private async Task AssertTheFoundPageIsNotKeptAsync()
    {
        _clock.Advance(DocumentReceiver.TransientFor);
        await _documents.SubmitAsync([$"https://{Host}/other"], Ct);
        Assert.Equal((1, 1), (await CountAsync("document"), await CountAsync("job WHERE job_type = 'FETCH_PAGE'")));
    }

    private async Task AssertWaitingAsync(SearchRun run)
    {
        var waiting = await StoredAsync(run);
        Assert.Equal((SearchRunStatus.Waiting, "fake"), (waiting.Status, waiting.Provider));
        Assert.Equal([("ALLOWED", null), ("NOT_ALLOWED", null), ("DUPLICATE_URL", null), ("NOT_ALLOWED", null)], waiting.Results!.Select(Outcome));
        Assert.Equal([Host], waiting.AllowedHosts);
        var job = await JobOfAsync(run);
        Assert.Equal((JobStatus.Pending, "SEARCH_DOCUMENTS_PENDING", 0), (job.Status, job.ErrorCode, job.AttemptCount));
    }

    private async Task AssertFoundPersonIsAHitAsync(CaseId caseId)
    {
        var revision = (await _cases.GetAnalysisAsync(caseId, 2, Ct))!;
        var person = Assert.Single(Assert.Single(revision.Result.Documents!).Persons);
        Assert.Equal((Name, RetrievalMode.SourceSearch, true), (person.Name, person.Mode, person.Candidate));
        Assert.Contains(revision.Result.Alerts, h => h.Profile.ProfileKey == person.ProfileKey);
        Assert.Contains(revision.Lineage!.InputFiles, f => f.Name == FoundFile(Page));
    }

    [Fact]
    public async Task A_run_writes_no_revision_for_a_page_judged_not_negative_and_one_for_a_page_not_read()
    {
        var caseId = await CaseAsync();
        string[] found = [Page];
        _texts[Page] = $"今日天氣晴朗，{Name}出席活動。";
        var searches = Job(new(new FakeWebSearch(_ => FakeWebSearch.Results(found))));
        async Task<SearchRun> DoneAsync()
        {
            var run = (await searches.SubmitAsync(caseId, Ct))!;
            return await RunUntilSettledAsync(new(_jobs, new() { RetryDelay = TimeSpan.Zero }, _clock, Documents(new FakeJudge()).Fetcher, searches), run);
        }

        var done = await DoneAsync();
        await AssertNoRevisionAsync(done, caseId);

        found = [Page, OtherPage];
        done = await DoneAsync();
        Assert.Equal((SearchRunStatus.Completed, (int?)2, 1), (done.Status, done.Revision, done.DocumentsNotRead));
        Assert.Equal([("ALLOWED", "JUDGED_NOT_NEGATIVE"), ("ALLOWED", "DOCUMENT_NOT_READ"), ("DUPLICATE_URL", null), ("DUPLICATE_URL", null)], done.Results!.Select(Outcome));
        Assert.Equal(DocumentStatus.Refused, done.Results![1].DocumentStatus);
        var revision = (await _cases.GetAnalysisAsync(caseId, 2, Ct))!;
        Assert.Equal((new LatestSearch(done.SearchId, 1), null), (revision.Result.LatestSearch, revision.Result.Documents));

        Assert.Null((await DoneAsync()).Revision);
        Assert.Equal(2, await RevisionAsync(caseId));
    }

    private async Task AssertNoRevisionAsync(SearchRun done, CaseId caseId)
    {
        Assert.Equal((SearchRunStatus.Completed, (int?)null, 0), (done.Status, done.Revision, done.DocumentsNotRead));
        Assert.Equal((("ALLOWED", "JUDGED_NOT_NEGATIVE"), PageTier.NotNegative), (Outcome(done.Results![0]), done.Results[0].Tier));
        Assert.Equal(new LatestSearchState(done.SearchId, SearchRunStatus.Completed, 0), (await _storedCases.GetSummaryAsync(caseId, Ct))!.WebSearch);
    }

    [Fact]
    public async Task A_run_whose_results_are_all_refused_completes_at_once_fetching_nothing()
    {
        var searches = Job(new(FakeWebSearch.Finding(Page, "https://news.example.test:8443/s/3")) { Allowed = [] });
        var run = (await searches.SubmitAsync(await CaseAsync(), Ct))!;

        Assert.Equal(1, await Worker(searches).RunOnceAsync(Ct));

        var done = await StoredAsync(run);
        Assert.Equal((SearchRunStatus.Completed, (int?)null), (done.Status, done.Revision));
        Assert.Equal(["NOT_ALLOWED", "URL_REFUSED", "NOT_ALLOWED", "URL_REFUSED"], done.Results!.Select(r => Outcome(r).Outcome));
        Assert.Equal(0, await CountAsync("job WHERE job_type = 'FETCH_PAGE'"));
    }

    [Fact]
    public async Task A_found_page_redirected_off_the_allowlist_is_not_pinned_and_one_redirected_within_it_is()
    {
        var caseId = await CaseAsync();
        _texts[OtherPage] = _texts[Page];
        _redirects[Page] = "https://blog.example.org/x";
        _redirects[OtherPage] = $"https://{Host}/moved";
        var searches = Finding(Page, OtherPage);
        var run = (await searches.SubmitAsync(caseId, Ct))!;

        var done = await RunUntilSettledAsync(Worker(searches), run);

        Assert.Equal((SearchRunStatus.Completed, 2), (done.Status, done.Revision));
        Assert.Equal([("ALLOWED", "PAGE_OFF_ALLOWLIST"), ("ALLOWED", "PINNED")], done.Results!.Take(2).Select(Outcome));
        Assert.Equal([FoundFile(OtherPage)], (await _cases.LatestInputAsync(caseId, Ct))!.Keys.Where(DocumentSnapshots.IsFile));
    }

    [Fact]
    public async Task Two_runs_keeping_the_same_url_both_conclude_and_a_reanalysis_past_the_bound_reads_the_pinned_document()
    {
        var (caseA, caseB) = (await CaseAsync(), await CaseAsync("s-search-b"));
        var searches = Finding(Page);
        var (runA, runB) = ((await searches.SubmitAsync(caseA, Ct))!, (await searches.SubmitAsync(caseB, Ct))!);
        await Assert.ThrowsAsync<DocumentsPendingException>(() => RunAsync(searches, runA));
        _clock.Advance(TimeSpan.FromMinutes(59));
        await Assert.ThrowsAsync<DocumentsPendingException>(() => RunAsync(searches, runB));
        await FetchQueuedAsync(Page);
        Assert.Equal(2, await RunAsync(searches, runA));
        _clock.Advance(TimeSpan.FromMinutes(58));
        await _documents.SubmitAsync([OtherPage], transient: true, Ct);

        Assert.Equal(2, await RunAsync(searches, runB));
        var (storedA, storedB) = (await StoredAsync(runA), await StoredAsync(runB));
        Assert.Equal((SearchRunStatus.Completed, 2, SearchRunStatus.Completed, 2), (storedA.Status, storedA.Revision, storedB.Status, storedB.Revision));
        Assert.Equal(("ALLOWED", "PINNED"), Outcome(storedB.Results![0]));

        _clock.Advance(TimeSpan.FromMinutes(62));
        await _documents.SubmitAsync([$"https://{Host}/s/3"], transient: true, Ct);
        Assert.Null(await _documents.GetAsync(DocumentId.Of(Page), Ct));
        var stored = (await _cases.LatestInputAsync(caseA, Ct))!;
        Assert.Equal(3, (await _caseService.ReanalyzeAsync(caseA, TxtCaseReader.ReadFiles(stored), Ct, stored))!.CurrentRevision);
        await AssertReadsThePinnedPersonAsync(caseA);
    }

    private async Task AssertReadsThePinnedPersonAsync(CaseId caseA)
    {
        var person = Assert.Single(Assert.Single((await _cases.GetAnalysisAsync(caseA, 3, Ct))!.Result.Documents!).Persons);
        Assert.Equal((Name, RetrievalMode.SourceSearch), (person.Name, person.Mode));
    }
}

using Aml.Core.Cases;
using Aml.Core.Cases.State;
using Aml.Core.Search;
using Aml.Infra.Cases.Txt;
using Aml.Services.Cases;
using Aml.Services.Cases.CaseJobs;
using Aml.Services.Ports;
using Dapper;

namespace Aml.Tests.Resilience.Cases;

[Resilience(typeof(CaseSearchJob))]
public sealed class SearchWriteRaceTests : SearchJobTestBase
{
    private sealed class WriteBetweenTheReads(ICaseStore inner, Func<Task> writeOnce) : ICaseStore
    {
        private Func<Task>? _pending = writeOnce;

        public bool Armed { get; set; }

        public async Task<IReadOnlyDictionary<string, string>?> LatestInputAsync(CaseId caseId, CancellationToken ct) =>
            await AfterFirstRead(await inner.LatestInputAsync(caseId, ct));

        public async Task<CaseRecord?> GetAsync(CaseId caseId, CancellationToken ct) => await AfterFirstRead(await inner.GetAsync(caseId, ct));

        private async Task<T> AfterFirstRead<T>(T read)
        {
            if (Armed && Interlocked.Exchange(ref _pending, null) is { } write) await write();
            return read;
        }

        public Task<CaseRecord> CreateAsync(CaseRecord record, NewJob analysis, CancellationToken ct) => inner.CreateAsync(record, analysis, ct);
        public Task<CaseStanding?> GetStandingAsync(CaseId caseId, CancellationToken ct) => inner.GetStandingAsync(caseId, ct);
        public Task<IReadOnlyList<(long Number, CaseChange Change)>> FinishesAsync(long after, int limit, CancellationToken ct) => inner.FinishesAsync(after, limit, ct);
        public Task<bool> AcceptAnalysisAsync(CaseRecord accepted, AnalysisRecord analysis, RevisionInput input, CancellationToken ct) =>
            inner.AcceptAnalysisAsync(accepted, analysis, input, ct);
        public Task<AnalysisRecord?> GetAnalysisAsync(CaseId caseId, int revision, CancellationToken ct) => inner.GetAnalysisAsync(caseId, revision, ct);
        public Task<IReadOnlyList<RevisionLine>> RevisionsAsync(CaseId caseId, NumberedPage page, CancellationToken ct) => inner.RevisionsAsync(caseId, page, ct);
        public Task<IReadOnlyList<CaseRecord>> SearchAsync(CaseQuery query, PageAsked page, CancellationToken ct) => inner.SearchAsync(query, page, ct);
    }

    [Fact]
    public async Task An_attempt_paused_past_its_lease_does_not_write_over_the_run_another_completed()
    {
        var caseId = await CaseAsync();
        await ReadAsync(Page);
        var searches = Finding(Page);
        var run = (await searches.SubmitAsync(caseId, Ct))!;

        await Assert.ThrowsAsync<InvalidOperationException>(() => RunAsync(searches, run,
            async () => Assert.Equal(2, (await _db.RunHeldAsync(searches, run, Ct, owner: "another")).Revision)));

        var stored = await StoredAsync(run);
        Assert.Equal((SearchRunStatus.Completed, (int?)2, 2), (stored.Status, stored.Revision, await RevisionAsync(caseId)));
    }

    [Fact]
    public async Task Two_runs_of_one_case_interleaved_both_pin_their_documents()
    {
        var caseId = await CaseAsync();
        _texts[OtherPage] = _texts[Page];
        await ReadAsync(Page);
        await ReadAsync(OtherPage);
        var (a, b) = (Finding(Page), Finding(OtherPage));
        var (runA, runB) = ((await a.SubmitAsync(caseId, Ct))!, (await b.SubmitAsync(caseId, Ct))!);
        var interleaved = false;

        await Assert.ThrowsAsync<CaseInputSupersededException>(() => RunAsync(a, runA, async () =>
        {
            if (interleaved) return;
            interleaved = true;
            Assert.Equal(2, await RunAsync(b, runB));
        }));
        Assert.Equal(3, await RunAsync(a, runA));

        Assert.Equal(new[] { FoundFile(Page), FoundFile(OtherPage) }.Order(StringComparer.Ordinal),
            (await _cases.LatestInputAsync(caseId, Ct))!.Keys.Where(DocumentSnapshots.IsFile).Order(StringComparer.Ordinal));
    }

    [Fact]
    public async Task A_search_superseded_between_its_two_reads_is_deferred_on_its_last_attempt_and_completes_on_the_newest_input()
    {
        const string id = "90000188";
        var profile = ListSearchFiles.FileName(id);
        var files = ListSearchFiles.Case(Name, tableRows: [id]);
        files[profile] = ListSearchFiles.Profile(id, [Name], []);
        var caseId = (await _caseService.CreateAsync("s-search", new TriggerEventId("e-search"), TxtCaseReader.ReadFiles(files), Ct, files)).CaseId;
        var changed = new Dictionary<string, string>(files) { [profile] = ListSearchFiles.Profile(id, [Name], [], dob: "1980/5") };
        await ReadAsync(Page);
        var store = new WriteBetweenTheReads(_cases, async () => Assert.Equal(2, (await _caseService.ReanalyzeAsync(caseId, TxtCaseReader.ReadFiles(changed), Ct, changed))!.CurrentRevision));
        var searches = Job(new(FakeWebSearch.Finding(Page)) { Cases = store });
        var run = (await searches.SubmitAsync(caseId, Ct))!;
        store.Armed = true;
        var worker = Worker(searches, maxAttempts: 1);

        await worker.RunOnceAsync(Ct);
        var deferred = await JobOfAsync(run);
        Assert.Equal((JobStatus.Pending, CaseDocumentReanalysis.InputSuperseded, 0, (int?)null), (deferred.Status, deferred.ErrorCode, deferred.AttemptCount, deferred.AnalysisRevision));

        await worker.RunOnceAsync(Ct);
        var done = await JobOfAsync(run);
        Assert.Equal((JobStatus.Succeeded, 1, (int?)3), (done.Status, done.AttemptCount, done.AnalysisRevision));
        var input = (await _cases.LatestInputAsync(caseId, Ct))!;
        Assert.Equal((changed[profile], true), (input[profile], input.ContainsKey(FoundFile(Page))));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task An_attempt_standing_still_before_its_write_past_the_bound_writes_no_revision_no_run_names(bool saidAlready)
    {
        var caseId = await CaseAsync();
        if (saidAlready) await RunWithNothingSubmittedAsync(caseId);
        var written = saidAlready ? 3 : 2;
        await ReadAsync(Page);
        var searches = Finding(Page);
        var run = (await searches.SubmitAsync(caseId, Ct))!;
        var ended = 0;

        await Assert.ThrowsAsync<CaseInputSupersededException>(() => RunAsync(searches, run, async () =>
        {
            if (await _searches.GetIntentAsync(run.SearchId, Ct) is null || ended++ > 0) return;
            await using (var c = await _db.OpenAsync(Ct)) await c.ExecuteAsync("DELETE FROM document");
            Assert.Equal(written, (await _db.RunHeldAsync(searches, run, Ct, owner: "another")).Revision);
        }));

        var stored = await StoredAsync(run);
        Assert.Equal((SearchRunStatus.Completed, (int?)written, (int?)1, written), (stored.Status, stored.Revision, stored.DocumentsNotRead, await RevisionAsync(caseId)));
        Assert.Equal(new LatestSearch(run.SearchId, 1), (await _cases.GetAnalysisAsync(caseId, written, Ct))!.Result.LatestSearch);
    }

    private async Task RunWithNothingSubmittedAsync(CaseId caseId)
    {
        var unsent = Job(new(FakeWebSearch.Finding(Page)) { SubmitsTo = new ReadOnlyDocuments() });
        Assert.Equal(2, await _clock.PassUntilAsync(RunAsync(unsent, (await unsent.SubmitAsync(caseId, Ct))!)));
    }
}

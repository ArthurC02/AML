using Aml.Core.Cases;
using Aml.Core.Search;
using Aml.Infra.Cases.Txt;
using Aml.Services.Cases.CaseJobs;
using Aml.Services.Ports;
using Dapper;

namespace Aml.Tests.Architecture.Cases;

[Architecture(typeof(CaseSearchJob))]
public sealed class SearchWritesOnceTests : SearchJobTestBase
{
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

    private async Task StoppedBeforeCompletionAsync(SearchRun run) =>
        Assert.True(await _searches.SaveAsync(await StoredAsync(run) with { Status = SearchRunStatus.Waiting, Revision = null, CompletedAt = null }, SearchAttempts.Owner, Ct));

    private async Task<int> ReanalyseAsync(CaseId caseId, Dictionary<string, string> files) =>
        (await _caseService.ReanalyzeAsync(caseId, TxtCaseReader.ReadFiles(files), Ct, files))!.CurrentRevision;

    private async Task<Dictionary<string, string>> InputAsync(CaseId caseId) => new((await _cases.LatestInputAsync(caseId, Ct))!);

    private async Task<int> ReanalyseWithoutFoundFilesAsync(CaseId caseId) =>
        await ReanalyseAsync(caseId, (await InputAsync(caseId)).Where(f => !DocumentSnapshots.IsFound(f.Key)).ToDictionary());

    private async Task ChangeDocumentAsync()
    {
        await using var c = await _db.OpenAsync(Ct);
        Assert.Equal(1, await c.ExecuteAsync("UPDATE document SET title = '另一標題' WHERE document_id = @documentId", new { documentId = DocumentId.Of(Page).ToString() }));
    }

    private Func<Task> FailsAfterIntent(SearchRun run)
    {
        var failed = false;
        return async () =>
        {
            if (failed || await _searches.GetIntentAsync(run.SearchId, Ct) is null) return;
            failed = true;
            throw new IOException("disk");
        };
    }

    [Fact]
    public async Task A_run_records_only_the_revision_it_wrote_itself()
    {
        var caseId = await CaseAsync();
        await ReadAsync(Page);
        var searches = Finding(Page);
        var first = (await searches.SubmitAsync(caseId, Ct))!;
        Assert.Equal(2, await RunAsync(searches, first));
        Assert.Equal(3, await ReanalyseAsync(caseId, await InputAsync(caseId)));

        await StoppedBeforeCompletionAsync(first);
        Assert.Equal(2, await RunAsync(searches, first));
        var second = (await searches.SubmitAsync(caseId, Ct))!;
        Assert.Null(await RunAsync(searches, second));

        var (one, two) = (await StoredAsync(first), await StoredAsync(second));
        Assert.Equal((SearchRunStatus.Completed, (int?)2), (one.Status, one.Revision));
        Assert.Equal(("PINNED", (int?)null), (Outcome(two.Results![0]).Use, two.Revision));
        Assert.Equal(3, await RevisionAsync(caseId));
        Assert.Equal(first.SearchId, DocumentSnapshots.SearchId((await InputAsync(caseId))[FoundFile(Page)]));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_search_job_failing_between_its_revision_and_its_run_writes_one_revision(bool documentChanged)
    {
        var caseId = await CaseAsync();
        await ReadAsync(Page);
        var searches = Job(new(FakeWebSearch.Finding(Page)) { Store = new CompletionFailsOnce(_searches) });
        var run = (await searches.SubmitAsync(caseId, Ct))!;
        var worker = Worker(searches);

        await worker.RunOnceAsync(Ct);
        Assert.Equal((2, SearchRunStatus.Waiting), (await RevisionAsync(caseId), (await StoredAsync(run)).Status));
        if (documentChanged) await ChangeDocumentAsync();
        var done = await RunUntilSettledAsync(worker, run);

        var job = await JobOfAsync(run);
        Assert.Equal((SearchRunStatus.Completed, (int?)2, 2, JobStatus.Succeeded, (int?)2), (done.Status, done.Revision, await RevisionAsync(caseId), job.Status, job.AnalysisRevision));
    }

    [Fact]
    public async Task A_found_file_naming_no_run_is_not_taken_for_the_retry_s_own()
    {
        var caseId = await CaseAsync();
        await ReadAsync(Page);
        var searches = Finding(Page);
        Assert.Equal(2, await RunAsync(searches, (await searches.SubmitAsync(caseId, Ct))!));
        var name = FoundFile(Page);
        var stored = await InputAsync(caseId);
        stored[name] = DocumentSnapshots.Write(DocumentSnapshots.Read(stored[name]));
        Assert.Equal(3, await ReanalyseAsync(caseId, stored));
        var run = (await searches.SubmitAsync(caseId, Ct))!;
        Assert.Null(await RunAsync(searches, run));

        await StoppedBeforeCompletionAsync(run);
        Assert.Null(await RunAsync(searches, run));

        var done = await StoredAsync(run);
        Assert.Equal((SearchRunStatus.Completed, (int?)null, 3), (done.Status, done.Revision, await RevisionAsync(caseId)));
        Assert.Null(DocumentSnapshots.SearchId((await InputAsync(caseId))[name]));
    }

    [Fact]
    public async Task Another_run_s_file_of_the_same_name_is_not_taken_for_the_retry_s_own()
    {
        var caseId = await CaseAsync();
        await ReadAsync(Page);
        var searches = Finding(Page);
        var a = (await searches.SubmitAsync(caseId, Ct))!;
        await Assert.ThrowsAsync<IOException>(() => RunAsync(searches, a, FailsAfterIntent(a)));
        var b = (await searches.SubmitAsync(caseId, Ct))!;
        Assert.Equal(2, await RunAsync(searches, b));

        Assert.Null(await RunAsync(searches, a));

        Assert.Equal(((int?)null, (int?)2, 2), ((await StoredAsync(a)).Revision, (await StoredAsync(b)).Revision, await RevisionAsync(caseId)));
    }

    [Theory]
    [InlineData(2, false)]
    [InlineData(1, true)]
    public async Task A_retry_past_replaced_inputs_records_the_revision_it_wrote(int replaced, bool documentChanged)
    {
        var caseId = await CaseAsync();
        await ReadAsync(Page);
        var searches = Finding(Page);
        var run = (await searches.SubmitAsync(caseId, Ct))!;
        Assert.Equal(2, await RunAsync(searches, run));
        await StoppedBeforeCompletionAsync(run);
        for (var n = 1; n <= replaced; n++) Assert.Equal(2 + n, await ReanalyseWithoutFoundFilesAsync(caseId));
        if (documentChanged) await ChangeDocumentAsync();

        Assert.Equal(2, await RunAsync(searches, run));

        var done = await StoredAsync(run);
        Assert.Equal((SearchRunStatus.Completed, (int?)2, 2 + replaced), (done.Status, done.Revision, await RevisionAsync(caseId)));
    }

    [Fact]
    public async Task A_retry_after_its_announced_write_failed_writes_one_revision()
    {
        var caseId = await CaseAsync();
        await ReadAsync(Page);
        var searches = Finding(Page);
        var run = (await searches.SubmitAsync(caseId, Ct))!;
        await Assert.ThrowsAsync<IOException>(() => RunAsync(searches, run, FailsAfterIntent(run)));
        Assert.Equal(1, await RevisionAsync(caseId));

        Assert.Equal(2, await RunAsync(searches, run));

        Assert.Equal(((int?)2, 2, 1), ((await StoredAsync(run)).Revision, await RevisionAsync(caseId), (await _searches.GetIntentAsync(run.SearchId, Ct))!.BasisRevision));
    }

    [Fact]
    public async Task A_rerun_from_dead_letter_after_its_write_records_that_revision()
    {
        var caseId = await CaseAsync();
        await ReadAsync(Page);
        var searches = Job(new(FakeWebSearch.Finding(Page)) { Store = new CompletionFailsOnce(_searches) });
        var run = (await searches.SubmitAsync(caseId, Ct))!;
        var worker = Worker(searches, maxAttempts: 1);
        await worker.RunOnceAsync(Ct);
        Assert.Equal((SearchRunStatus.Failed, 2), ((await StoredAsync(run)).Status, await RevisionAsync(caseId)));
        Assert.Equal(3, await ReanalyseWithoutFoundFilesAsync(caseId));
        await ChangeDocumentAsync();

        Assert.Equal(1, await _jobs.RerunAsync(run.BatchId, _clock.GetUtcNow(), Ct));
        var done = await RunUntilSettledAsync(worker, run);

        Assert.Equal((SearchRunStatus.Completed, (int?)2, 3), (done.Status, done.Revision, await RevisionAsync(caseId)));
    }
}

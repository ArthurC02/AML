using Aml.Core.Cases.Assessment;
using Aml.Core.Cases.State;
using Aml.Infra.Cases.Persistence;
using Aml.Infra.Persistence;
using Aml.Services.Cases;
using Aml.Services.Cases.CaseJobs;
using Aml.Services.Jobs;

namespace Aml.Tests.Architecture.Cases;

[Architecture(typeof(StoredCases))]
public sealed class CaseChangesTests : ServiceTestBase
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private Task<CaseChanges> ReadAsync(string after, int size = 3) => _storedCases.GetChangesAsync(long.Parse(after, System.Globalization.CultureInfo.InvariantCulture), size, Ct);

    private static JobDispatcher Writer(SqliteDatabase db)
    {
        var cases = TestCases.Service(new CaseStore(db), TimeProvider.System, TestCases.Reading(TimeProvider.System));
        return new(JobStoreExtensions.Jobs(db), new BatchOptions(), TimeProvider.System, TestCases.AnalysisJob(db, cases));
    }

    private async Task<List<CaseId>> FollowAsync(Task writing)
    {
        var (seen, cursor, last) = (new List<CaseId>(), "0", false);
        for (var read = 1; !last || read > 0;)
        {
            last = writing.IsCompleted;
            var page = await ReadAsync(cursor);
            (cursor, read) = (page.Cursor, page.Items.Count);
            seen.AddRange(page.Items.Select(change => change.CaseId));
        }
        return seen;
    }

    [Fact]
    public async Task A_reader_that_keeps_its_cursor_sees_every_finish_once_while_two_processes_write()
    {
        var queued = new List<CaseId>();
        for (var i = 0; i < 24; i++) queued.Add(await _cases.QueueCaseAsync("s", $"e{i}", CaseFiles(), Ct));
        JobDispatcher[] writers = [Writer(_db), Writer(new SqliteDatabase(_test.ConnectionString))];

        var writing = Task.WhenAll(writers.Select(writer => Task.Run(async () => { while (await writer.RunOnceAsync(Ct) > 0) { } }, Ct)));
        var seen = await FollowAsync(writing);
        await writing;

        Assert.Equal(queued.Select(id => id.ToString()).Order(), seen.Select(id => id.ToString()).Order());
        Assert.Equal((await ReadAsync("0", 100)).Items.Select(change => change.CaseId), seen);
    }

    [Fact]
    public async Task A_Case_that_ends_without_a_result_is_listed_and_again_when_it_finishes_again()
    {
        var caseId = await _cases.QueueCaseAsync("s", "e", CaseFiles(), Ct);
        await new JobDispatcher(_jobs, new BatchOptions(), TimeProvider.System, TestCases.AnalysisJob(_db, _caseService, FakeCaseInputFiles.Unusable)).RunOnceAsync(Ct);
        var failed = await ReadAsync("0");
        Assert.Equal([(caseId, (ScreeningAssessment?)null, (int?)null)], failed.Items.Select(change => (change.CaseId, change.Result, change.Revision)));

        await Intake().ResumeAsync(caseId, Ct);
        Assert.Empty((await ReadAsync(failed.Cursor)).Items);
        await Dispatcher().RunOnceAsync(Ct);

        var progress = (await _storedCases.GetDetailAsync(caseId, Ct))!.Progress;
        Assert.Equal([(caseId, (ScreeningAssessment?)ScreeningAssessment.Review, (int?)1, progress.Since)],
            (await ReadAsync(failed.Cursor)).Items.Select(change => (change.CaseId, change.Result, change.Revision, change.FinishedAt)));
    }

    [Fact]
    public async Task A_failed_re_analysis_is_listed_with_its_problem_beside_the_earlier_result()
    {
        var caseId = await _cases.QueueCaseAsync("s", "e", CaseFiles(), Ct);
        await Dispatcher().RunOnceAsync(Ct);
        await _jobs.EnqueueAsync(new CaseAnalysisRequest(caseId, Sent: null).Job(), DateTimeOffset.UtcNow, Ct);
        await new JobDispatcher(_jobs, new BatchOptions(), TimeProvider.System, TestCases.AnalysisJob(_db, _caseService, FakeCaseInputFiles.Unusable)).RunOnceAsync(Ct);

        Assert.Equal([(1, null), (1, CaseAnalysisJob.InvalidInput)], (await ReadAsync("0")).Items.Select(change => (change.Revision ?? 0, change.Problem)));
    }
}

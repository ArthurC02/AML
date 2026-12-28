using Aml.Core.Cases;
using Aml.Core.Cases.State;
using Aml.Services.Cases.CaseJobs;
using Aml.Services.Cases.Intake;
using Aml.Services.Jobs;
using Aml.Services.Ports;
using Dapper;

namespace Aml.Tests.Integration.Cases;

[Integration(typeof(CaseIntake), typeof(CaseAnalysisJob))]
public sealed class CaseAnalysisJobTests : ServiceTestBase
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static CaseUpload Upload(IReadOnlyDictionary<string, string>? files = null) =>
        new((files ?? CaseFiles()).ToDictionary(f => f.Key, f => System.Text.Encoding.UTF8.GetBytes(f.Value)));

    private static NewCase Asked(string trigger = "e1") => new(new(Guid.CreateVersion7().ToString()), "s1", new(trigger));

    private JobDispatcher Failing() => new(_jobs, new BatchOptions(), TimeProvider.System, TestCases.AnalysisJob(_db, _caseService, FakeCaseInputFiles.Unusable));

    private async Task<CaseProgress> ProgressAsync(CaseId caseId) => (await _storedCases.GetDetailAsync(caseId, Ct))!.Progress;

    [Fact]
    public async Task A_created_Case_is_running_with_one_job_and_the_same_event_answers_the_same_Case()
    {
        var first = await Intake().CreateAsync(Asked(), Upload(), Ct);
        var again = await Intake().CreateAsync(Asked(), Upload(GoldenCaseFiles.Read("GC-12")), Ct);

        Assert.Equal((first.CaseId, 0, ProgressState.Running), (again.CaseId, first.CurrentRevision, first.Progress!.State));
        Assert.Equal((first.CaseId, JobStatus.Pending), Assert.Single(await _db.JobsAsync(Ct)) is var job ? (job.CaseId, job.Status) : default);

        await Dispatcher().RunOnceAsync(Ct);

        var analysed = (await _storedCases.GetSummaryAsync(first.CaseId, Ct))!;
        Assert.Equal((1, ProgressState.Finished), (analysed.CurrentRevision, analysed.Progress!.State));
    }

    [Fact]
    public async Task Files_that_cannot_be_read_store_nothing()
    {
        await Assert.ThrowsAsync<CaseInputException>(() => Intake().CreateAsync(Asked(), Upload(new Dictionary<string, string> { ["a.txt"] = "" }), Ct));

        await using var c = await _db.OpenAsync(Ct);
        Assert.Equal((0, 0), await c.QuerySingleAsync<(long, long)>("SELECT (SELECT COUNT(*) FROM aml_case), (SELECT COUNT(*) FROM job)"));
    }

    [Fact]
    public async Task A_first_analysis_that_fails_for_good_ends_the_Case_and_a_resume_runs_the_same_files()
    {
        var caseId = (await Intake().CreateAsync(Asked(), Upload(), Ct)).CaseId;
        Assert.Equal(1, await Failing().RunOnceAsync(Ct));

        var ended = await ProgressAsync(caseId);
        Assert.Equal((ProgressState.Finished, (CaseStep?)null, CaseAnalysisJob.InvalidInput), (ended.State, ended.Step, ended.Problem));

        Assert.True((await Intake().ResumeAsync(caseId, Ct))!.Value.Queued);
        Assert.Equal(ProgressState.Running, (await ProgressAsync(caseId)).State);
        await Dispatcher().RunOnceAsync(Ct);

        Assert.Equal((1, ProgressState.Finished, (string?)null), ((await _cases.GetAsync(caseId, Ct))!.CurrentRevision, (await ProgressAsync(caseId)).State, (await ProgressAsync(caseId)).Problem));
    }

    [Fact]
    public async Task New_files_replace_those_of_an_analysis_that_waits_or_failed_and_a_failed_re_analysis_keeps_the_earlier_result()
    {
        var caseId = (await Intake().CreateAsync(Asked(), Upload(), Ct)).CaseId;
        await Intake().ReanalyzeAsync(caseId, Upload(), Ct);
        await Dispatcher().RunOnceAsync(Ct);
        Assert.Equal([(JobStatus.DeadLetter, "INPUT_SUPERSEDED"), (JobStatus.Succeeded, null)], (await _db.JobsAsync(Ct)).Select(job => (job.Status, job.ErrorCode)));
        Assert.Equal((1, ProgressState.Finished), ((await _cases.GetAsync(caseId, Ct))!.CurrentRevision, (await ProgressAsync(caseId)).State));

        await Intake().ReanalyzeAsync(caseId, Upload(), Ct);
        await Failing().RunOnceAsync(Ct);

        Assert.Equal((1, CaseAnalysisJob.InvalidInput), ((await _storedCases.GetSummaryAsync(caseId, Ct))!.EffectiveRevision, (await ProgressAsync(caseId)).Problem));
        Assert.Null(await Intake().ReanalyzeAsync(new("no-such-case"), Upload(), Ct));
    }

    [Fact]
    public void A_list_being_imported_defers_the_analysis_without_spending_an_attempt() =>
        Assert.Equal(new JobOutcome.Defer("LIST_CHANGING"), TestCases.AnalysisJob(_db, _caseService).Outcome(new Aml.Services.PartiesAndLists.ListChangingException("changing")));
}

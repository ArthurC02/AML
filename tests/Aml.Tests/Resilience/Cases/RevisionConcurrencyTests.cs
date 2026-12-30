using Aml.Core.Cases;
using Aml.Infra.Cases.Txt;
using Aml.Services.Cases;
using Aml.Services.Cases.Intake;

namespace Aml.Tests.Resilience.Cases;

[Resilience(typeof(CaseService), typeof(CaseIntake))]
public sealed class RevisionConcurrencyTests : ServiceTestBase
{
    [Fact]
    public async Task Of_two_concurrent_analyses_of_one_revision_one_writes_and_the_other_is_told_its_input_is_older()
    {
        var ct = TestContext.Current.CancellationToken;
        var files = CaseFiles();
        var gathered = new GatheredInput(TxtCaseReader.ReadFiles(files), files);
        var opened = await _cases.CreateAsync(CaseRevisions.Opened("case-p1"), ct);

        var analyses = Enumerable.Range(0, 2).Select(_ => Task.Run(() => _caseService.Service.AnalyzeAsync(opened, gathered, new(null, IfStageAnswerMissing: true), ct), ct)).ToList();
        await Task.WhenAll(analyses).ContinueWith(_ => { }, ct, TaskContinuationOptions.None, TaskScheduler.Default);

        Assert.Equal(1, (await Assert.Single(analyses, a => a.IsCompletedSuccessfully)).CurrentRevision);
        Assert.IsType<CaseInputSupersededException>(Assert.Single(analyses, a => a.IsFaulted).Exception!.InnerException);
        Assert.Equal((1, 1), ((await _cases.GetAsync(opened.CaseId, ct))!.CurrentRevision, (await _cases.RevisionsAsync(opened.CaseId, new(0, 10), ct)).Count));
    }

    [Fact]
    public async Task Concurrent_creates_for_one_trigger_store_one_Case_with_one_job()
    {
        var ct = TestContext.Current.CancellationToken;

        var created = await Task.WhenAll(Enumerable.Range(0, 4).Select(_ => Task.Run(() => _cases.QueueCaseAsync("s", "evt-race", CaseFiles(), ct), ct)));

        var caseId = Assert.Single(created.Distinct());
        Assert.Equal(caseId, Assert.Single(await _db.JobsAsync(ct)).CaseId);
        Assert.Equal(1, await Dispatcher().RunOnceAsync(ct));
        Assert.Equal(1, (await _cases.GetAsync(caseId, ct))!.CurrentRevision);
    }

    [Fact]
    public async Task A_taken_revision_number_is_refused_and_nothing_is_stored()
    {
        var ct = TestContext.Current.CancellationToken;
        var c = await _cases.CreateAsync(CaseRevisions.Opened("case-p1b"), ct);
        Assert.True(await _cases.AcceptAsync(c, c.Next(CaseRevisions.Incomplete), ct, new Dictionary<string, string> { ["a"] = "first" }));
        Assert.False(await _cases.AcceptAsync(c, c.Next(CaseRevisions.Incomplete), ct, new Dictionary<string, string> { ["a"] = "second" }));
        Assert.Equal("first", (await _cases.LatestInputAsync(c.CaseId, ct))!["a"]);
    }

    [Fact]
    public async Task An_incomplete_analysis_keeps_the_effective_revision_before_it()
    {
        var ct = TestContext.Current.CancellationToken;
        var files = CaseFiles();
        files.Remove(ProfileName);
        var c = await _cases.CreateAsync(CaseRevisions.Opened("case-between"), ct);
        Assert.True(await _cases.AcceptAsync(c, c.Next(CaseRevisions.Complete), ct, new Dictionary<string, string> { ["a"] = "other" }));

        var after = (await _caseService.ReanalyzeAsync(c.CaseId, TxtCaseReader.ReadFiles(files), ct, files))!;

        Assert.Equal((2, 1, CaseStatus.Closed), (after.CurrentRevision, after.EffectiveRevision, after.Status));
        Assert.Equal(after, await _cases.GetAsync(c.CaseId, ct));
    }
}

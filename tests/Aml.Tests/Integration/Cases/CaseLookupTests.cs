using Aml.Core.Cases;
using Aml.Core.Cases.JudgmentLookups;
using Aml.Core.Cases.State;
using Aml.Core.PublicTextReading.Lookups;
using Aml.Services.Cases.CaseJobs;

namespace Aml.Tests.Integration.Cases;

[Integration(typeof(CaseLookupJob))]
public sealed class CaseLookupTests : LookedUpCaseTestBase
{
    private async Task<int> RevisionAsync(CaseId caseId) => (await _cases.GetAsync(caseId, Ct))!.CurrentRevision;

    [Fact]
    public async Task The_judgments_found_are_pinned_and_compared_in_one_revision()
    {
        var caseId = await CaseAsync();
        _lookups.Finds(First, Second);

        var run = await _lookups.LookUpAsync(caseId, Ct);

        Assert.Equal([("張文華|Chang Wen-hua", (int?)1980)], _lookups.Platform.Asked);
        Assert.Equal(100, _lookups.Platform.Most);
        Assert.Equal((LookupRunStatus.Completed, 1, (int?)2, true), (run.Status, run.BasisRevision, run.Revision, run.Result!.Complete));
        Assert.Equal([(First.JudgmentId!, true), (Second.JudgmentId!, true)], run.Result.Judgments.Select(j => (j.JudgmentId, j.Pinned)));
        Assert.Equal(new[] { First, Second }.Select(p => DocumentSnapshots.JudgmentFileName(p.DocumentId)).Order(StringComparer.Ordinal), await JudgmentFilesAsync(caseId));
        var analysis = (await _cases.GetAnalysisAsync(caseId, 2, Ct))!;
        Assert.Equal(["JY:TPDM,115,金訴,1,20260615,1-1", "JY:TPDM,115,金訴,2,20260715,1-1"], analysis.Result.Alerts.Select(h => h.Profile.ProfileKey.ToString()).Order(StringComparer.Ordinal));
        Assert.Equal(run.LookupId, analysis.Result.JudgmentLookup!.LookupId);
    }

    [Fact]
    public async Task The_stored_run_and_its_job_hold_nothing_of_the_customer()
    {
        var caseId = await CaseAsync();
        _lookups.Finds(First);

        await _lookups.LookUpAsync(caseId, Ct);

        await using var c = await _db.OpenAsync(Ct);
        var stored = await Dapper.SqlMapper.QueryAsync<string>(c, "SELECT run_json FROM judgment_lookup_run UNION ALL SELECT payload FROM job");
        Assert.Equal(2, stored.Count());
        Assert.All(stored, s => Assert.All(new[] { LookupJobs.Name, "\\u5F35", "Chang", "1980" }, own => Assert.DoesNotContain(own, s, StringComparison.OrdinalIgnoreCase)));
    }

    [Fact]
    public async Task Nothing_found_by_a_complete_lookup_is_said_on_the_Case()
    {
        var caseId = await CaseAsync();

        var run = await _lookups.LookUpAsync(caseId, Ct);

        Assert.Equal((true, (int?)2, 0), (run.Result!.Complete, run.Revision, run.Result.Judgments.Count));
        Assert.Equal("裁判書查詢完整；沒有載有同名者的裁判書；只含 2026-01-01 至 2026-12-03 已收集的刑事裁判書", (await _cases.GetAnalysisAsync(caseId, 2, Ct))!.Explanation!.JudgmentLookup);
    }

    [Fact]
    public async Task A_second_lookup_that_comes_to_the_same_writes_no_revision()
    {
        var caseId = await CaseAsync();
        _lookups.Finds(First);
        await _lookups.LookUpAsync(caseId, Ct);
        _lookups.Platform.Found = _lookups.Platform.Found with { Coverage = FakeJudgmentLookup.Covered with { IndexReadAt = T0 } };
        _clock.Advance(TimeSpan.FromSeconds(1));

        var again = await _lookups.LookUpAsync(caseId, Ct);

        Assert.Equal((LookupRunStatus.Completed, (int?)null, 2), (again.Status, again.Revision, await RevisionAsync(caseId)));
        Assert.Equal(T0, again.Result!.Coverage!.IndexReadAt);
        Assert.Single(await JudgmentFilesAsync(caseId));
        Assert.Equal(T0, (await _storedCases.GetSummaryAsync(caseId, Ct))!.JudgmentLookup!.Coverage!.IndexReadAt);
    }

    [Fact]
    public async Task A_lookup_that_covers_fewer_days_writes_a_revision()
    {
        var caseId = await CaseAsync();
        await _lookups.LookUpAsync(caseId, Ct);
        var fewer = DocumentLookups.Collected with { Through = DocumentLookups.Collected.Through.AddDays(-1) };
        _lookups.Platform.Found = _lookups.Platform.Found with { Coverage = FakeJudgmentLookup.Covered with { Judgments = fewer } };

        var run = await _lookups.LookUpAsync(caseId, Ct);

        Assert.Equal(3, run.Revision);
        Assert.Equal(fewer.Through, (await _cases.GetAnalysisAsync(caseId, 3, Ct))!.Result.JudgmentLookup!.Coverage!.Judgments!.Through);
    }

    [Fact]
    public async Task The_summary_says_what_the_latest_lookup_and_search_did_not_check()
    {
        var caseId = await CaseAsync();
        var before = (await _storedCases.GetSummaryAsync(caseId, Ct))!;
        Assert.Equal((null, null), (before.JudgmentLookup, before.WebSearch));
        _lookups.Platform.Found = _lookups.Platform.Found with { Incomplete = [LookupIncompleteness.MorePages] };

        var run = await _lookups.LookUpAsync(caseId, Ct);

        var looked = (await _storedCases.GetSummaryAsync(caseId, Ct))!.JudgmentLookup!;
        Assert.Equal((run.LookupId, LookupRunStatus.Completed, false), (looked.LookupId, looked.Status, looked.Complete));
        Assert.Equal(["MORE_PAGES"], looked.Incomplete);
        Assert.Equal(DocumentLookups.Collected.Through, looked.Coverage!.Judgments!.Through);
        _clock.Advance(TimeSpan.FromSeconds(1));
        var queued = await _lookups.SubmitAsync(caseId, Ct);
        Assert.Equal(new LatestLookupState(queued.LookupId, LookupRunStatus.Queued, false, null, null), (await _storedCases.GetSummaryAsync(caseId, Ct))!.JudgmentLookup);
    }

    [Fact]
    public async Task What_the_platform_could_not_check_is_said_on_the_run_and_the_Case()
    {
        var caseId = await CaseAsync();
        _lookups.Platform.Found = new([], 2, [LookupIncompleteness.JudgmentsNotCollected], FakeJudgmentLookup.Covered);

        var run = await _lookups.LookUpAsync(caseId, Ct);

        Assert.Equal((LookupRunStatus.Completed, false, 2), (run.Status, run.Result!.Complete, run.Result.LeftOut));
        Assert.Equal(["JUDGMENTS_NOT_COLLECTED"], run.Result.Incomplete);
        Assert.StartsWith("裁判書查詢不完整，不得視為查無裁判書（", (await _cases.GetAnalysisAsync(caseId, 2, Ct))!.Explanation!.JudgmentLookup, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_judgment_found_and_not_read_is_listed_unpinned_and_the_lookup_is_incomplete()
    {
        var caseId = await CaseAsync();
        _lookups.Finds(First, Second);
        _lookups.Documents.Documents.Remove(Second.DocumentId);

        var run = await _lookups.LookUpAsync(caseId, Ct);

        Assert.Equal(["DOCUMENT_NOT_READ"], run.Result!.Incomplete);
        Assert.Equal([(First.DocumentId, true), (Second.DocumentId, false)], run.Result.Judgments.Select(j => (j.DocumentId, j.Pinned)));
        Assert.Single(await JudgmentFilesAsync(caseId));
    }

    [Fact]
    public async Task A_legal_person_is_not_sent_and_is_not_supported_never_nothing_found()
    {
        var caseId = await CaseAsync(taxId: "12345675");

        var run = await _lookups.LookUpAsync(caseId, Ct);

        Assert.Empty(_lookups.Platform.Asked);
        Assert.Equal((LookupRunStatus.NotSupported, false, null), (run.Status, run.Result!.Complete, run.Result.Coverage));
        Assert.Equal(["SUBJECT_KIND_NOT_SUPPORTED"], run.Result.Incomplete);
        Assert.Equal("裁判書查詢不完整，不得視為查無裁判書（受檢對象是法人，尚不支援查詢）", (await _cases.GetAnalysisAsync(caseId, 2, Ct))!.Explanation!.JudgmentLookup);
    }

    [Fact]
    public async Task An_unknown_Case_queues_nothing() => Assert.Null(await _lookups.Job.SubmitAsync(new CaseId("no-such-case"), Ct));
}

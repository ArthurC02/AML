using Aml.Core.Cases;
using Aml.Core.Cases.JudgmentLookups;
using Aml.Core.Cases.State;
using Aml.Core.PublicTextReading.Lookups;
using Aml.Core.PublicTextReading.Pages;
using Aml.Infra.Cases.Txt;
using Aml.Services.Cases.CaseJobs;

namespace Aml.Tests.Integration.Cases;

/// <summary>A Case's judgment lookup on SQLite (external-sources.md#the-judgment-lookup-of-a-case): what is asked, what is
/// pinned, when a revision is written, and what the run keeps. Invented names.</summary>
[Integration(typeof(CaseLookupJob))]
public sealed class CaseLookupTests : ServiceTestBase
{
    private readonly LookupJobs _lookups;

    private readonly ManualTimeProvider _clock = new(T0);

    public CaseLookupTests() => _lookups = new(_db, _cases, _caseService, _clock);

    private static readonly PageRecord First = LookupJobs.Judgment("TPDM,115,金訴,1,20260615,1", $"被告{LookupJobs.Name}犯詐欺取財罪，處有期徒刑一年。");
    private static readonly PageRecord Second = LookupJobs.Judgment("TPDM,115,金訴,2,20260715,1", $"被告{LookupJobs.Name}涉嫌洗錢，遭起訴。");

    private async Task<CaseId> CaseAsync(string? taxId = null)
    {
        var files = ListSearchFiles.Case(taxId is null ? LookupJobs.Name : "大明實業股份有限公司", "Chang Wen-hua", taxId: taxId);
        return (await _caseService.CreateAsync("s-lookup", new TriggerEventId("e-lookup"), TxtCaseReader.ReadFiles(files), Ct, files)).CaseId;
    }

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private async Task<int> RevisionAsync(CaseId caseId) => (await _cases.GetAsync(caseId, Ct))!.CurrentRevision;

    private async Task<IReadOnlyList<string>> JudgmentFilesAsync(CaseId caseId) =>
        [.. (await _cases.LatestInputAsync(caseId, Ct))!.Keys.Where(PageSnapshots.IsJudgment).Order(StringComparer.Ordinal)];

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
        Assert.Equal(new[] { First, Second }.Select(p => PageSnapshots.JudgmentFileName(p.PageId)).Order(StringComparer.Ordinal), await JudgmentFilesAsync(caseId));
        var analysis = (await _cases.GetAnalysisAsync(caseId, 2, Ct))!;
        Assert.Equal(["JY:TPDM,115,金訴,1,20260615,1-1", "JY:TPDM,115,金訴,2,20260715,1-1"], analysis.Result.Hits.Select(h => h.Profile.ProfileKey.ToString()).Order(StringComparer.Ordinal));
        Assert.Equal(run.LookupId, analysis.Result.JudgmentLookup!.LookupId);
    }

    // 101 judgments, 100 a lookup: the second passes those the Case holds, takes the last and is complete; the next one finds the same,
    // and one withdrawn leaves.
    [Fact]
    public async Task A_further_lookup_takes_the_judgments_past_the_most_of_the_one_before()
    {
        var platform = new PagedJudgments(60) { Held = LookupJobs.Judgments(101) };
        var lookups = new LookupJobs(_db, _cases, _caseService, _clock, platform: platform.Client(_clock));
        lookups.Finds([.. platform.Held]);
        var caseId = await CaseAsync();

        var first = await lookups.LookUpAsync(caseId, Ct);
        Assert.Equal((false, 100, 100), (first.Result!.Complete, first.Result.Judgments.Count, (await JudgmentFilesAsync(caseId)).Count));
        Assert.Equal(["MORE_PAGES"], first.Result.Incomplete);

        var second = await lookups.LookUpAsync(caseId, Ct);
        Assert.Equal((true, (int?)3, 101), (second.Result!.Complete, second.Revision, second.Result.Judgments.Count(j => j.Pinned)));
        Assert.Contains(PageSnapshots.JudgmentFileName(platform.Held[100].PageId), await JudgmentFilesAsync(caseId));

        var third = await lookups.LookUpAsync(caseId, Ct);
        Assert.Equal((null, true), (third.Revision, third.Result!.Complete));

        lookups.Documents.Pages.Remove(platform.Held[0].PageId);
        platform.Held = [.. platform.Held.Skip(1)];
        Assert.True((await lookups.LookUpAsync(caseId, Ct)).Result!.Complete);
        Assert.Equal(platform.Held.Select(j => PageSnapshots.JudgmentFileName(j.PageId)).Order(StringComparer.Ordinal), await JudgmentFilesAsync(caseId));
    }

    // Listed by its name, its text being read again: the Case keeps and compares the text it has, and the lookup says it is not checked.
    [Fact]
    public async Task A_held_judgment_listed_and_not_readable_now_stays_pinned_in_an_incomplete_lookup()
    {
        var caseId = await CaseAsync();
        _lookups.Finds(First);
        await _lookups.LookUpAsync(caseId, Ct);
        _lookups.Documents.Pages[First.PageId] = First with { Status = PageStatus.Pending };

        var run = await _lookups.LookUpAsync(caseId, Ct);

        Assert.Equal(["PAGE_NOT_READ"], run.Result!.Incomplete);
        Assert.True(Assert.Single(run.Result.Judgments).Pinned);
        Assert.Single(await JudgmentFilesAsync(caseId));
    }

    // The run and its job hold no name and no birth year; the names the Case holds are its own.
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

    // The next lookup of a Case (tracking, a rerun by hand) that comes to the same writes nothing, though the index was read later.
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

    // The platform lost a day it had: what the Case says it covers is no longer so.
    [Fact]
    public async Task A_lookup_that_covers_fewer_days_writes_a_revision()
    {
        var caseId = await CaseAsync();
        await _lookups.LookUpAsync(caseId, Ct);
        var fewer = LookupPages.Collected with { Through = LookupPages.Collected.Through.AddDays(-1) };
        _lookups.Platform.Found = _lookups.Platform.Found with { Coverage = FakeJudgmentLookup.Covered with { Judgments = fewer } };

        var run = await _lookups.LookUpAsync(caseId, Ct);

        Assert.Equal(3, run.Revision);
        Assert.Equal(fewer.Through, (await _cases.GetAnalysisAsync(caseId, 3, Ct))!.Result.JudgmentLookup!.Coverage!.Judgments!.Through);
    }

    // Nothing before the first; then the latest run as it stands, the queued one covering nothing yet.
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
        Assert.Equal(LookupPages.Collected.Through, looked.Coverage!.Judgments!.Through);
        _clock.Advance(TimeSpan.FromSeconds(1));
        var queued = await _lookups.SubmitAsync(caseId, Ct);
        Assert.Equal(new LatestLookupState(queued.LookupId, LookupRunStatus.Queued, false, null, null), (await _storedCases.GetSummaryAsync(caseId, Ct))!.JudgmentLookup);
    }

    // The client named the judgment by its page id before a lookup found it: the lookup's later text is read, and both go when it is withdrawn.
    [Fact]
    public async Task A_judgment_also_pinned_by_its_page_id_is_read_as_the_lookup_read_it_and_leaves_with_it()
    {
        var files = ListSearchFiles.Case(LookupJobs.Name);
        files[PageSnapshots.FileName(First.PageId)] = PageSnapshots.Write(LookupJobs.Judgment(First.JudgmentId!.Value, "舊的全文。"));
        var caseId = (await _caseService.CreateAsync("s-lookup", new TriggerEventId("e-lookup"), TxtCaseReader.ReadFiles(files), Ct, files)).CaseId;
        _lookups.Finds(First);

        await _lookups.LookUpAsync(caseId, Ct);

        Assert.Equal(First.Text, Assert.Single(TxtCaseReader.ReadFiles((await _cases.LatestInputAsync(caseId, Ct))!).Pages!).Text);
        _lookups.Finds();
        _lookups.Documents.Pages.Clear();
        await _lookups.LookUpAsync(caseId, Ct);
        Assert.DoesNotContain((await _cases.LatestInputAsync(caseId, Ct))!.Keys, PageSnapshots.IsFile);
    }

    public enum HeldNow { Gone, Read, Pending, Refused }

    // What a lookup does not list says nothing of a judgment the Case holds: only "no such document" takes it away.
    [Theory]
    [InlineData(HeldNow.Gone, true, 1)]
    [InlineData(HeldNow.Gone, false, 1)]
    [InlineData(HeldNow.Read, true, 2)]
    [InlineData(HeldNow.Pending, true, 2)]
    [InlineData(HeldNow.Refused, true, 2)]
    public async Task A_judgment_held_and_not_listed_leaves_only_when_the_platform_has_no_such_document(HeldNow now, bool complete, int held)
    {
        var caseId = await CaseAsync();
        _lookups.Finds(First, Second);
        await _lookups.LookUpAsync(caseId, Ct);
        _lookups.Finds(First);
        if (now == HeldNow.Gone) _lookups.Documents.Pages.Remove(Second.PageId);
        else _lookups.Documents.Pages[Second.PageId] = Second with { Status = Enum.Parse<PageStatus>(now.ToString()) };
        if (!complete) _lookups.Platform.Found = _lookups.Platform.Found with { Incomplete = [LookupIncompleteness.IndexRowUnreadable] };

        var run = await _lookups.LookUpAsync(caseId, Ct);

        Assert.Equal((complete, (int?)3), (run.Result!.Complete, run.Revision));
        Assert.Equal(held, (await JudgmentFilesAsync(caseId)).Count);
        Assert.Equal(2, (await _cases.GetAnalysisAsync(caseId, 2, Ct))!.Result.Hits.Count);
    }

    // The lookup says what the one before said, and a judgment it had already not listed is withdrawn: the revision names its run.
    [Fact]
    public async Task A_judgment_withdrawn_after_it_was_last_listed_leaves_in_a_revision_of_its_own()
    {
        var caseId = await CaseAsync();
        _lookups.Finds(First, Second);
        await _lookups.LookUpAsync(caseId, Ct);
        _lookups.Finds(First);
        await _lookups.LookUpAsync(caseId, Ct);
        _lookups.Documents.Pages.Remove(Second.PageId);

        var run = await _lookups.LookUpAsync(caseId, Ct);

        Assert.Equal(4, run.Revision);
        Assert.Equal([PageSnapshots.JudgmentFileName(First.PageId)], await JudgmentFilesAsync(caseId));
        Assert.Equal(run.LookupId, (await _cases.GetAnalysisAsync(caseId, 4, Ct))!.Result.JudgmentLookup!.LookupId);
    }

    [Theory]
    [InlineData(LookupIncompleteness.JudgmentsNotCollected, "JUDGMENTS_NOT_COLLECTED")]
    [InlineData(LookupIncompleteness.IndexRowUnreadable, "INDEX_ROW_UNREADABLE")]
    [InlineData(LookupIncompleteness.PageNotRead, "PAGE_NOT_READ")]
    public async Task What_the_platform_could_not_check_is_said_on_the_run_and_the_Case(LookupIncompleteness cause, string code)
    {
        var caseId = await CaseAsync();
        _lookups.Platform.Found = new([], 2, [cause], FakeJudgmentLookup.Covered);

        var run = await _lookups.LookUpAsync(caseId, Ct);

        Assert.Equal((LookupRunStatus.Completed, false, 2), (run.Status, run.Result!.Complete, run.Result.LeftOut));
        Assert.Equal([code], run.Result.Incomplete);
        Assert.StartsWith("裁判書查詢不完整，不得視為查無裁判書（", (await _cases.GetAnalysisAsync(caseId, 2, Ct))!.Explanation!.JudgmentLookup, StringComparison.Ordinal);
    }

    // Found by name, gone or being read again when its text was asked for.
    [Fact]
    public async Task A_judgment_found_and_not_read_is_listed_unpinned_and_the_lookup_is_incomplete()
    {
        var caseId = await CaseAsync();
        _lookups.Finds(First, Second);
        _lookups.Documents.Pages.Remove(Second.PageId);

        var run = await _lookups.LookUpAsync(caseId, Ct);

        Assert.Equal(["PAGE_NOT_READ"], run.Result!.Incomplete);
        Assert.Equal([(First.PageId, true), (Second.PageId, false)], run.Result.Judgments.Select(j => (j.PageId, j.Pinned)));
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

using Aml.Core.Cases;
using Aml.Core.Cases.Assessment;
using Aml.Core.Cases.State;
using Aml.Infra.Cases.Txt;
using Aml.Services.Cases;
using Aml.Services.Host;
using Aml.Services.Ports;

namespace Aml.Tests.Integration.Cases;

[Integration(typeof(StoredCases), typeof(CaseService))]
public sealed class CaseReadTests : ServiceTestBase
{
    [Fact]
    public async Task Revisions_are_listed_with_the_effective_one_and_their_change_counts()
    {
        var ct = TestContext.Current.CancellationToken;
        var files = CaseFiles();
        var input = TxtCaseReader.ReadFiles(files);
        var c = await _caseService.CreateAsync("s", new TriggerEventId("e"), input, ct, files);
        var reanalyzed = (await _caseService.ReanalyzeAsync(c.CaseId, input, ct, files))!;
        var partial = reanalyzed.Next(CaseRevisions.Incomplete);
        Assert.True(await _cases.AcceptAsync(reanalyzed, partial, ct));
        var second = (await _cases.GetAnalysisAsync(c.CaseId, 2, ct))!;
        PairChange change = new(ProfileKey.Of("DJ:1"), PairChangeKind.ResultChanged, "REVIEW", "HIT");
        var fourth = second with { Revision = 4, Explanation = second.Explanation! with { ChangesFromPreviousRevision = [change, change] } };
        Assert.True(await _cases.AcceptAsync(reanalyzed.Accept(partial), fourth, ct));

        var list = (await _storedCases.GetRevisionsAsync(c.CaseId, ct))!;

        Assert.Equal([1, 2, 3, 4], list.Select(r => r.Revision));
        Assert.Equal([false, false, false, true], list.Select(r => r.Effective));
        Assert.Equal([null, 0, null, 2], list.Select(r => r.Changes));
        Assert.Equal(ScreeningAssessment.NotEvaluated, list[2].CaseResult);
        Assert.Null(await _storedCases.GetRevisionsAsync(new CaseId("no-such-case"), ct));
    }

    [Fact]
    public async Task A_case_holds_its_effective_revision_s_record()
    {
        var ct = TestContext.Current.CancellationToken;
        var opened = await _cases.CreateAsync(CaseRevisions.Opened("c1"), ct);
        CaseRecord[] stored = [CaseRevisions.After(CaseRevisions.Incomplete), CaseRevisions.After(CaseRevisions.Incomplete, CaseRevisions.Complete)];
        Assert.True(await _cases.AcceptAsync(opened, opened.Next(CaseRevisions.Incomplete), ct));
        var withoutEffective = await _storedCases.GetDetailAsync(opened.CaseId, ct);
        Assert.True(await _cases.AcceptAsync(stored[0], stored[0].Next(CaseRevisions.Complete), ct));
        Assert.True(await _cases.AcceptAsync(stored[1], stored[1].Next(CaseRevisions.Incomplete), ct));

        var detail = (await _storedCases.GetDetailAsync(opened.CaseId, ct))!;

        Assert.Equal((1, null), (withoutEffective!.Case.CurrentRevision, withoutEffective.Effective));
        Assert.Equal((3, 2), (detail.Case.CurrentRevision, detail.Effective!.Revision));
        Assert.Null(await _storedCases.GetDetailAsync(new CaseId("no-such-case"), ct));
    }

    [Fact]
    public async Task A_case_candidate_list_cut_by_top_is_marked_truncated()
    {
        const CandidateSource source = CandidateSource.CaseTable;
        var ct = TestContext.Current.CancellationToken;
        var files = GoldenCaseFiles.Read("GC-01");
        var created = await _caseService.CreateAsync("s", new TriggerEventId("e"), TxtCaseReader.ReadFiles(files), ct, files);

        var all = (await _caseCandidates.GetAsync(created.CaseId, source, 10, ct))!;
        Assert.Equal(2, all.Count);
        Assert.All(all, c => Assert.False(c.Truncated));
        var cut = Assert.Single((await _caseCandidates.GetAsync(created.CaseId, source, 1, ct))!);
        Assert.True(cut.Truncated);
        Assert.Null(await _caseCandidates.GetAsync(new CaseId("unknown"), source, 10, ct));
    }

    [Fact]
    public async Task Only_the_call_that_inserts_a_case_reports_it_as_inserted()
    {
        var ct = TestContext.Current.CancellationToken;
        var files = CaseFiles();
        var input = TxtCaseReader.ReadFiles(files);

        var (first, inserted) = await _caseService.CreateOrGetAsync("s", new TriggerEventId("e"), input, ct, files);
        Assert.True(inserted);
        var (again, insertedAgain) = await _caseService.CreateOrGetAsync("s", new TriggerEventId("e"), input, ct, files);
        Assert.Equal((first.CaseId, false, 1), (again.CaseId, insertedAgain, again.CurrentRevision));

        await _cases.CreateAsync(CaseRevisions.Opened("case-r0", "e-r0"), ct);
        var (resumed, insertedResumed) = await _caseService.CreateOrGetAsync("s", new TriggerEventId("e-r0"), input, ct, files);
        Assert.Equal((new CaseId("case-r0"), true, 1), (resumed.CaseId, insertedResumed, resumed.CurrentRevision));
        Assert.False((await _caseService.CreateOrGetAsync("s", new TriggerEventId("e-r0"), input, ct, files)).Inserted);
    }

    [Fact]
    public async Task Search_pages_through_every_match_once_in_key_order()
    {
        var ct = TestContext.Current.CancellationToken;
        DateTimeOffset[] times = [T0, T0.AddTicks(1), T0.AddTicks(1), T0.AddTicks(2), T0.AddTicks(3)];
        for (var i = 0; i < times.Length; i++)
            await _cases.CreateAsync(CaseRecord.Opened(new(new CaseId($"case-{i}"), "subject-a", new TriggerEventId($"evt-{i}")), times[i]), ct);
        await _cases.CreateAsync(CaseRecord.Opened(new(new CaseId("case-other"), "subject-b", new TriggerEventId("evt-0")), T0), ct);

        var seen = new List<string>();
        (DateTimeOffset, string)? after = null;
        for (var pages = 0; ; pages++)
        {
            var page = await _storedCases.SearchAsync(new CaseQuery("subject-a", null), new(2, after), ct);
            seen.AddRange(page.Items.Select(i => i.CaseId.ToString()));
            if (page.NextPageToken is null) break;
            Assert.True(PageToken.TryDecode(page.NextPageToken, out var key));
            after = key;
            Assert.True(pages < 5, "paging does not end");
        }

        Assert.Equal(["case-0", "case-1", "case-2", "case-3", "case-4"], seen);
        Assert.Equal(["case-0", "case-other"], (await _storedCases.SearchAsync(new CaseQuery(null, new TriggerEventId("evt-0")), new(10), ct)).Items.Select(i => i.CaseId.ToString()));
        Assert.Equal(["case-other"], (await _storedCases.SearchAsync(new CaseQuery("subject-b", new TriggerEventId("evt-0")), new(10), ct)).Items.Select(i => i.CaseId.ToString()));
    }
}

using Aml.Core.Cases;
using Aml.Core.Cases.Assessment;
using Aml.Core.Cases.State;
using Aml.Infra.Cases.Txt;
using Aml.Services.Cases;
using Aml.Services.Host;
using Aml.Services.Ports;

namespace Aml.Tests.Integration.Cases;

/// <summary>Reading Cases back: the revision list and keyset-paged search.</summary>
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
        await _caseService.ReanalyzeAsync(c.CaseId, input, ct, files);
        Assert.True(await _cases.AcceptAnalysisAsync(Partial(c.CaseId, 3), CaseStatus.InReview, null, ct));
        var second = (await _cases.GetAnalysisAsync(c.CaseId, 2, ct))!;
        PairChange change = new(new("1"), ProfileKey.Of("DJ:1"), PairChangeKind.ResultChanged, "REVIEW", "HIT");
        Assert.True(await _cases.AcceptAnalysisAsync(second with { Revision = 4, Explanation = second.Explanation! with { ChangesFromPreviousRevision = [change, change] } },
            CaseStatus.InReview, null, ct));

        var list = (await _storedCases.GetRevisionsAsync(c.CaseId, ct))!;

        Assert.Equal([1, 2, 3, 4], list.Select(r => r.Revision));
        Assert.Equal([false, false, false, true], list.Select(r => r.Effective));
        Assert.Equal([null, 0, null, 2], list.Select(r => r.Changes));
        Assert.Equal(ScreeningAssessment.NotEvaluated, list[2].CaseResult);
        Assert.Null(await _storedCases.GetRevisionsAsync(new CaseId("no-such-case"), ct));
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

        // A Case left at revision 0 (its first analysis failed) is still being created: the call that writes its first
        // revision creates it, and the next one finds it.
        await _cases.CreateAsync(new CaseRecord(new CaseId("case-r0"), "s", new TriggerEventId("e-r0"), CaseStatus.Open, 0, null, T0, T0), ct);
        var (resumed, insertedResumed) = await _caseService.CreateOrGetAsync("s", new TriggerEventId("e-r0"), input, ct, files);
        Assert.Equal((new CaseId("case-r0"), true, 1), (resumed.CaseId, insertedResumed, resumed.CurrentRevision));
        Assert.False((await _caseService.CreateOrGetAsync("s", new TriggerEventId("e-r0"), input, ct, files)).Inserted);

        // Concurrent creates: exactly one writes the first revision.
        var race = await Task.WhenAll(Enumerable.Range(0, 4).Select(_ => Task.Run(() => _caseService.CreateOrGetAsync("s", new TriggerEventId("e-race"), input, ct, files), ct)));
        Assert.Single(race, r => r.Inserted);
        Assert.Single(race.Select(r => r.Case.CaseId).Distinct());
    }

    [Fact]
    public async Task Search_pages_through_every_match_once_in_key_order()
    {
        var ct = TestContext.Current.CancellationToken;
        // Two Cases share a creation time, so the id breaks the tie across a page boundary; times one tick apart check the
        // token and the stored text keep full precision.
        DateTimeOffset[] times = [T0, T0.AddTicks(1), T0.AddTicks(1), T0.AddTicks(2), T0.AddTicks(3)];
        for (var i = 0; i < times.Length; i++)
            await _cases.CreateAsync(new CaseRecord(new CaseId($"case-{i}"), "subject-a", new TriggerEventId($"evt-{i}"), CaseStatus.Open, 0, null, times[i], times[i]), ct);
        await _cases.CreateAsync(new CaseRecord(new CaseId("case-other"), "subject-b", new TriggerEventId("evt-0"), CaseStatus.Open, 0, null, T0, T0), ct);

        var seen = new List<string>();
        (DateTimeOffset, string)? after = null;
        for (var pages = 0; ; pages++)
        {
            var page = await _storedCases.SearchAsync(new CaseQuery("subject-a", null), 2, after, ct);
            seen.AddRange(page.Items.Select(i => i.CaseId.ToString()));
            if (page.NextPageToken is null) break;
            Assert.True(PageToken.TryDecode(page.NextPageToken, out var key));
            after = key;
            Assert.True(pages < 5, "paging does not end");
        }

        Assert.Equal(["case-0", "case-1", "case-2", "case-3", "case-4"], seen);
        Assert.Equal(["case-0", "case-other"], (await _storedCases.SearchAsync(new CaseQuery(null, new TriggerEventId("evt-0")), 10, null, ct)).Items.Select(i => i.CaseId.ToString()));
        Assert.Equal(["case-other"], (await _storedCases.SearchAsync(new CaseQuery("subject-b", new TriggerEventId("evt-0")), 10, null, ct)).Items.Select(i => i.CaseId.ToString()));
    }
}

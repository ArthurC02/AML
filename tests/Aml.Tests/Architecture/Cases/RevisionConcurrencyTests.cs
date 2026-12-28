using Aml.Core.Cases;
using Aml.Core.Cases.State;
using Aml.Infra.Cases.Txt;
using Aml.Services.Cases;

namespace Aml.Tests.Architecture.Cases;

[Architecture(typeof(CaseService))]
public sealed class RevisionConcurrencyTests : ServiceTestBase
{
    [Fact]
    public async Task Two_concurrent_analyses_of_one_case_both_succeed_as_revisions_1_and_2()
    {
        var ct = TestContext.Current.CancellationToken;
        var files = CaseFiles();
        var input = TxtCaseReader.ReadFiles(files);
        var c = await _cases.CreateAsync(CaseRevisions.Opened("case-p1"), ct);

        var results = await Task.WhenAll(
            Task.Run(() => _caseService.ReanalyzeAsync(c.CaseId, input, ct, files), ct),
            Task.Run(() => _caseService.ReanalyzeAsync(c.CaseId, input, ct, files), ct));

        Assert.Equal([1, 2], results.Select(r => r!.CurrentRevision).Order());
        Assert.Equal(2, (await _cases.GetAsync(c.CaseId, ct))!.CurrentRevision);
        Assert.NotNull(await _cases.GetAnalysisAsync(c.CaseId, 1, ct));
        Assert.NotNull(await _cases.GetAnalysisAsync(c.CaseId, 2, ct));
    }

    [Fact]
    public async Task Concurrent_creates_for_one_trigger_store_one_first_revision()
    {
        var ct = TestContext.Current.CancellationToken;
        var files = CaseFiles();
        var input = TxtCaseReader.ReadFiles(files);

        var results = await Task.WhenAll(Enumerable.Range(0, 4).Select(_ =>
            Task.Run(() => _caseService.CreateOrGetAsync("s", new TriggerEventId("evt-race"), input, ct, files), ct)));

        Assert.Single(results, r => r.Inserted);
        var caseId = Assert.Single(results.Select(r => r.Case.CaseId).Distinct());
        Assert.All(results, r => Assert.Equal(1, r.Case.CurrentRevision));
        Assert.Equal(1, (await _cases.GetAsync(caseId, ct))!.CurrentRevision);
        Assert.Null(await _cases.GetAnalysisAsync(caseId, 2, ct));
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

    [Theory]
    [InlineData(2, 3)]
    [InlineData(3, null)]
    public async Task An_analysis_retries_a_taken_revision_number_up_to_the_limit(int taken, int? written)
    {
        var ct = TestContext.Current.CancellationToken;
        var files = CaseFiles();
        var c = await _cases.CreateAsync(CaseRevisions.Opened($"case-taken-{taken}"), ct);
        var service = TestCases.Service(new TakenFirst(_cases, CaseRevisions.Incomplete, taken), TimeProvider.System);

        var analysis = service.ReanalyzeAsync(c.CaseId, TxtCaseReader.ReadFiles(files), ct, files);

        if (written is { } revision) Assert.Equal(revision, (await analysis)!.CurrentRevision);
        else Assert.Equal($"Case {c.CaseId}: revision {taken} was taken by another analysis {taken} times", (await Assert.ThrowsAsync<Aml.Services.Cases.RevisionConflictException>(() => analysis)).Message);
        Assert.Equal((written ?? taken, written is null ? 0 : 1),
            ((await _cases.GetAsync(c.CaseId, ct))!.CurrentRevision, (await _cases.RevisionsAsync(c.CaseId, ct)).Count(r => r.CaseResult != Aml.Core.Cases.Assessment.ScreeningAssessment.NotEvaluated)));
    }

    [Fact]
    public async Task An_incomplete_analysis_keeps_the_effective_revision_another_wrote_meanwhile()
    {
        var ct = TestContext.Current.CancellationToken;
        var files = CaseFiles();
        files.Remove(ProfileName);
        var c = await _cases.CreateAsync(CaseRevisions.Opened("case-between"), ct);
        var service = TestCases.Service(new TakenFirst(_cases, CaseRevisions.Complete, times: 1), TimeProvider.System);

        var after = (await service.ReanalyzeAsync(c.CaseId, TxtCaseReader.ReadFiles(files), ct, files))!;

        Assert.Equal((2, 1, CaseStatus.Closed), (after.CurrentRevision, after.EffectiveRevision, after.Status));
        Assert.Equal(after, await _cases.GetAsync(c.CaseId, ct));
    }

    private sealed class TakenFirst(Aml.Services.Ports.ICaseStore inner, CaseAnalysis other, int times) : Aml.Services.Ports.ICaseStore
    {
        private int _taken;

        public async Task<bool> AcceptAnalysisAsync(CaseRecord accepted, AnalysisRecord analysis, IReadOnlyDictionary<string, string>? files, CancellationToken ct)
        {
            var basis = (await inner.GetAsync(accepted.CaseId, ct))!;
            if (_taken++ < times) Assert.True(await inner.AcceptAsync(basis, basis.Next(other), ct, new Dictionary<string, string> { ["a"] = "other" }));
            return await inner.AcceptAnalysisAsync(accepted, analysis, files, ct);
        }

        public Task<CaseRecord> CreateAsync(CaseRecord record, CancellationToken ct) => inner.CreateAsync(record, ct);
        public Task<CaseRecord?> GetAsync(CaseId caseId, CancellationToken ct) => inner.GetAsync(caseId, ct);
        public Task<AnalysisRecord?> GetAnalysisAsync(CaseId caseId, int revision, CancellationToken ct) => inner.GetAnalysisAsync(caseId, revision, ct);
        public Task<IReadOnlyList<RevisionLine>> RevisionsAsync(CaseId caseId, CancellationToken ct) => inner.RevisionsAsync(caseId, ct);
        public Task<IReadOnlyList<CaseRecord>> SearchAsync(Aml.Services.Ports.CaseQuery query, (DateTimeOffset At, string Id)? after, int limit, CancellationToken ct) =>
            inner.SearchAsync(query, after, limit, ct);
        public Task<IReadOnlyDictionary<string, string>?> LatestInputAsync(CaseId caseId, CancellationToken ct) => inner.LatestInputAsync(caseId, ct);
    }

}

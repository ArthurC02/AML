using Aml.Core.Cases;
using Aml.Core.Cases.State;
using Aml.Infra.Cases.Txt;
using Aml.Services.Cases;

namespace Aml.Tests.Architecture.Cases;

/// <summary>
/// Revision numbering under concurrency and retries: concurrent analyses and creates, a Case left at revision 0, a
/// taken revision number refused and retried up to the limit.
/// </summary>
[Architecture(typeof(CaseService))]
public sealed class RevisionConcurrencyTests : ServiceTestBase
{
    [Fact]
    public async Task Two_concurrent_analyses_of_one_case_both_succeed_as_revisions_1_and_2()
    {
        var ct = TestContext.Current.CancellationToken;
        var files = CaseFiles();
        var input = TxtCaseReader.ReadFiles(files);
        var c = await _cases.CreateAsync(new CaseRecord(new CaseId("case-p1"), "s", new TriggerEventId("e"), CaseStatus.Open, 0, null, T0, T0), ct);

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
            Task.Run(() => _caseService.CreateAsync("s", new TriggerEventId("evt-race"), input, ct, files), ct)));

        Assert.Single(results.Select(r => r.CaseId).Distinct());
        Assert.All(results, r => Assert.Equal(1, r.CurrentRevision));
        Assert.Equal(1, (await _cases.GetAsync(results[0].CaseId, ct))!.CurrentRevision);
        Assert.Null(await _cases.GetAnalysisAsync(results[0].CaseId, 2, ct));
    }

    [Fact]
    public async Task A_case_left_at_revision_0_gets_its_first_analysis_on_retry()
    {
        var ct = TestContext.Current.CancellationToken;
        var files = CaseFiles();
        var interrupted = await _cases.CreateAsync(new CaseRecord(new CaseId("case-r0"), "s", new TriggerEventId("evt-r0"), CaseStatus.Open, 0, null, T0, T0), ct);

        var resumed = await _caseService.CreateAsync("s", new TriggerEventId("evt-r0"), TxtCaseReader.ReadFiles(files), ct, files);

        Assert.Equal((interrupted.CaseId, 1), (resumed.CaseId, resumed.CurrentRevision));
    }

    [Fact]
    public async Task A_taken_revision_number_is_refused_and_nothing_is_stored()
    {
        var ct = TestContext.Current.CancellationToken;
        var c = await _cases.CreateAsync(new CaseRecord(new CaseId("case-p1b"), "s", new TriggerEventId("e"), CaseStatus.Open, 0, null, T0, T0), ct);
        Assert.True(await _cases.AcceptAnalysisAsync(Partial(c.CaseId, 1), CaseStatus.Open, new Dictionary<string, string> { ["a"] = "first" }, ct));
        Assert.False(await _cases.AcceptAnalysisAsync(Partial(c.CaseId, 1), CaseStatus.Open, new Dictionary<string, string> { ["a"] = "second" }, ct));
        Assert.Equal("first", (await _cases.LatestInputAsync(c.CaseId, ct))!["a"]);
    }

    // CaseService takes a revision number at most MaxRevisionAttempts (3) times: two numbers taken by other analyses and the
    // third free is written as revision 3; three taken fail the analysis, and nothing of it is stored.
    [Theory]
    [InlineData(2, 3)]
    [InlineData(3, null)]
    public async Task An_analysis_retries_a_taken_revision_number_up_to_the_limit(int taken, int? written)
    {
        var ct = TestContext.Current.CancellationToken;
        var files = CaseFiles();
        var c = await _cases.CreateAsync(new CaseRecord(new CaseId($"case-taken-{taken}"), "s", new TriggerEventId($"e-{taken}"), CaseStatus.Open, 0, null, T0, T0), ct);
        var service = new Aml.Services.Cases.CaseService(new TakenFirst(_cases, taken), TimeProvider.System, TestDates.Taipei, "test", new Aml.Services.Cases.ProfileLineage(FakeProfileExports.AsIs));

        var analysis = service.ReanalyzeAsync(c.CaseId, TxtCaseReader.ReadFiles(files), ct, files);

        if (written is { } revision) Assert.Equal(revision, (await analysis)!.CurrentRevision);
        else Assert.Equal($"Case {c.CaseId}: revision {taken} was taken by another analysis {taken} times", (await Assert.ThrowsAsync<InvalidOperationException>(() => analysis)).Message);
        Assert.Equal((written ?? taken, written is null ? 0 : 1),
            ((await _cases.GetAsync(c.CaseId, ct))!.CurrentRevision, (await _cases.RevisionsAsync(c.CaseId, ct)).Count(r => r.CaseResult != Aml.Core.Cases.Assessment.ScreeningAssessment.NotEvaluated)));
    }

    /// <summary>The Case store with another analysis writing the revision number each of the first <paramref name="times"/> writes takes.</summary>
    private sealed class TakenFirst(Aml.Services.Ports.ICaseStore inner, int times) : Aml.Services.Ports.ICaseStore
    {
        private int _taken;

        public async Task<bool> AcceptAnalysisAsync(AnalysisRecord analysis, CaseStatus status, IReadOnlyDictionary<string, string>? files, CancellationToken ct)
        {
            if (_taken++ < times) Assert.True(await inner.AcceptAnalysisAsync(Partial(analysis.CaseId, analysis.Revision), status, new Dictionary<string, string> { ["a"] = "other" }, ct));
            return await inner.AcceptAnalysisAsync(analysis, status, files, ct);
        }

        public Task<CaseRecord> CreateAsync(CaseRecord record, CancellationToken ct) => inner.CreateAsync(record, ct);
        public Task<CaseRecord?> GetAsync(CaseId caseId, CancellationToken ct) => inner.GetAsync(caseId, ct);
        public Task<AnalysisRecord?> GetAnalysisAsync(CaseId caseId, int revision, CancellationToken ct) => inner.GetAnalysisAsync(caseId, revision, ct);
        public Task<IReadOnlyList<RevisionLine>> RevisionsAsync(CaseId caseId, CancellationToken ct) => inner.RevisionsAsync(caseId, ct);
        public Task<IReadOnlyList<CaseRecord>> SearchAsync(string? subjectRef, TriggerEventId? triggerEventId, (DateTimeOffset At, string Id)? after, int limit, CancellationToken ct) =>
            inner.SearchAsync(subjectRef, triggerEventId, after, limit, ct);
        public Task<IReadOnlyDictionary<string, string>?> LatestInputAsync(CaseId caseId, CancellationToken ct) => inner.LatestInputAsync(caseId, ct);
    }

}

using Aml.Core.Cases;
using Aml.Core.Cases.Assessment;
using Aml.Core.Cases.Explanation;
using Aml.Core.Cases.State;
using Aml.Core.IdentityAdjudication;
using Aml.Services.Cases;
using Aml.Services.Ports;

namespace Aml.Tests.Unit.Cases;

[Unit(typeof(StoredCases))]
public class StoredCasesTests
{
    private static readonly DateTimeOffset T0 = new(2026, 12, 1, 0, 0, 0, TimeSpan.Zero);

    private static readonly StoredCases Stored = new(new Store(), null!, null!);

    [Theory]
    [InlineData("effective", 1, null, 2)]
    [InlineData("effective", 1, 1, 1)]
    [InlineData("effective", 1, 3, 3)]
    [InlineData("effective", 9, null, null)]
    [InlineData("none", 1, null, null)]
    [InlineData("none", 1, 1, 1)]
    [InlineData("unknown", 1, null, null)]
    public async Task An_alert_is_read_from_the_effective_revision_unless_one_is_named(string caseId, int alertNumber, int? revision, int? read)
    {
        var alert = await Stored.GetAlertAsync(new CaseId(caseId), alertNumber, revision, TestContext.Current.CancellationToken);

        (int, ProfileId)? expected = read is { } r ? (r, new ProfileId($"P{r}")) : null;
        Assert.Equal(expected, alert is { } h ? (h.Revision, h.Alert.ProfileId) : null);
    }

    [Theory]
    [InlineData("effective", true, 2)]
    [InlineData("none", true, null)]
    [InlineData("unknown", false, null)]
    public async Task A_case_holds_its_effective_revision_s_record(string caseId, bool found, int? effective)
    {
        var detail = await Stored.GetDetailAsync(new CaseId(caseId), TestContext.Current.CancellationToken);

        Assert.Equal((found, effective), (detail is not null, detail?.Effective?.Revision));
    }

    private sealed class Store : ICaseStore
    {
        private readonly Dictionary<CaseId, CaseRecord> _cases = new()
        {
            [new CaseId("effective")] = new(new CaseId("effective"), "s", new TriggerEventId("e1"), CaseStatus.InReview, 3, 2, T0, T0),
            [new CaseId("none")] = new(new CaseId("none"), "s", new TriggerEventId("e2"), CaseStatus.Open, 1, null, T0, T0),
        };

        public Task<CaseRecord?> GetAsync(CaseId caseId, CancellationToken ct) => Task.FromResult(_cases.GetValueOrDefault(caseId));

        public Task<AnalysisRecord?> GetAnalysisAsync(CaseId caseId, int revision, CancellationToken ct) =>
            Task.FromResult(_cases.TryGetValue(caseId, out var c) && revision >= 1 && revision <= c.CurrentRevision ? Analysis(caseId, revision) : null);

        private static AnalysisRecord Analysis(CaseId caseId, int revision) => new(caseId, revision, ScreeningAssessment.Review, new CaseAnalysis([], [], []),
            new CaseExplanation(ScreeningAssessment.Review, [Alert(revision)], [], [], null), null, null, T0);

        private static AlertExplanation Alert(int revision) => new(1, "s", new($"P{revision}"), ProfileKey.Of($"DJ:{revision}"), null, [], false, [], [], false, [], [], [], [], [],
            null, null, [], IdentityDecision.Review, ScreeningAssessment.Review, null, [], Leaning.None, null!, [], [], [], null!)
        {
            EvidenceScore = null!,
        };

        public Task<CaseRecord> CreateAsync(CaseRecord record, CancellationToken ct) => throw new NotSupportedException();
        public Task<bool> AcceptAnalysisAsync(CaseRecord accepted, AnalysisRecord analysis, IReadOnlyDictionary<string, string>? files, CancellationToken ct) =>
            throw new NotSupportedException();
        public Task<IReadOnlyList<RevisionLine>> RevisionsAsync(CaseId caseId, CancellationToken ct) => throw new NotSupportedException();
        public Task<IReadOnlyList<CaseRecord>> SearchAsync(CaseQuery query, (DateTimeOffset At, string Id)? after, int limit, CancellationToken ct) =>
            throw new NotSupportedException();
        public Task<IReadOnlyDictionary<string, string>?> LatestInputAsync(CaseId caseId, CancellationToken ct) => throw new NotSupportedException();
    }
}

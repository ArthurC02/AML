using System.Text.Json;
using Aml.Core.Cases;
using Aml.Core.Cases.Assessment;
using Aml.Core.Cases.State;
using Aml.Core.SharedKernel;
using Aml.Infra.Cases.Persistence;
using Aml.Services.Ports;

namespace Aml.Tests.Integration.Cases;

/// <summary>Repository contract: the same suite must pass on SQL Server or Oracle before either replaces SQLite.</summary>
[Integration(typeof(CaseStore))]
public sealed class CaseStoreTests : IDisposable
{
    private readonly TestDatabase _test = new();
    private readonly CaseStore _store;
    private static readonly DateTimeOffset T0 = new(2026, 11, 2, 0, 0, 0, TimeSpan.Zero);

    public CaseStoreTests()
    {
        _store = new CaseStore(_test.Db);
    }

    public void Dispose() => _test.Dispose();

    private static CaseRecord NewCase(string trigger = "evt-1") =>
        new(new CaseId(Guid.CreateVersion7().ToString()), "subject-1", new TriggerEventId(trigger), CaseStatus.Open, 0, null, T0, T0);

    private static AnalysisRecord Analysis(CaseId caseId, int revision) =>
        new(caseId, revision, ScreeningAssessment.Review, new CaseAnalysis([], [], []), null, null, null, T0.AddMinutes(revision));

    [Fact]
    public async Task Round_trip_and_idempotent_create()
    {
        var ct = TestContext.Current.CancellationToken;
        var first = await _store.CreateAsync(NewCase(), ct);
        var again = await _store.CreateAsync(NewCase(), ct);

        Assert.Equal(first.CaseId, again.CaseId);
        var loaded = await _store.GetAsync(first.CaseId, ct);
        Assert.Equal(first, loaded);
    }

    [Fact]
    public async Task Accepting_a_revision_moves_the_case_and_a_late_revision_never_overwrites()
    {
        var ct = TestContext.Current.CancellationToken;
        var c = await _store.CreateAsync(NewCase(), ct);

        Assert.True(await _store.AcceptAnalysisAsync(Analysis(c.CaseId, 2), CaseStatus.InReview, null, ct));
        Assert.False(await _store.AcceptAnalysisAsync(Analysis(c.CaseId, 1), CaseStatus.Closed, null, ct));

        var loaded = (await _store.GetAsync(c.CaseId, ct))!;
        Assert.Equal(2, loaded.CurrentRevision);
        Assert.Equal(2, loaded.EffectiveRevision);
        Assert.Equal(CaseStatus.InReview, loaded.Status);
        // The late revision is kept as history.
        Assert.NotNull(await _store.GetAnalysisAsync(c.CaseId, 1, ct));
        Assert.Equal(ScreeningAssessment.Review, (await _store.GetAnalysisAsync(c.CaseId, 2, ct))!.CaseResult);
    }

    [Fact]
    public async Task Lineage_quality_revisions_and_search_round_trip()
    {
        var ct = TestContext.Current.CancellationToken;
        var c = await _store.CreateAsync(NewCase(), ct);
        var other = await _store.CreateAsync(NewCase("evt-2"), ct);
        var lineage = new AnalysisLineage([new InputFile("a.txt", "h1")], [new ProfileUse(new("1"), AnalysisLineage.ListDatabase, 2, "h2")],
            "policy", "codes", StoredFormat.Version, "app", new DateOnly(2026, 11, 4), [new NameFrequencyUse("TW", "s.txt", 5, 100)], "weights", "score-proposal-0.4");
        var quality = new AnalysisQuality(1, 9, 3, 1, 0, 3 / 9.0, 1 / 9.0, 0, 0, new Dictionary<string, int> { ["F"] = 2 });
        var stored = Analysis(c.CaseId, 1) with { Lineage = lineage, Quality = quality };
        Assert.True(await _store.AcceptAnalysisAsync(stored, CaseStatus.InReview, null, ct));
        Assert.True(await _store.AcceptAnalysisAsync(Analysis(c.CaseId, 2) with { CaseResult = ScreeningAssessment.NotEvaluated }, CaseStatus.InReview, null, ct));

        var loaded = (await _store.GetAnalysisAsync(c.CaseId, 1, ct))!;
        Assert.Equal(JsonSerializer.Serialize(stored, AmlJson.Options), JsonSerializer.Serialize(loaded, AmlJson.Options));
        Assert.Equal([(1, true), (2, false)], (await _store.RevisionsAsync(c.CaseId, ct)).Select(r => (r.Revision, r.Effective)));

        Assert.Equal(other.CaseId, Assert.Single(await _store.SearchAsync(new CaseQuery(null, new TriggerEventId("evt-2")), null, 10, ct)).CaseId);
        var first = Assert.Single(await _store.SearchAsync(new CaseQuery("subject-1", null), null, 1, ct));
        var next = Assert.Single(await _store.SearchAsync(new CaseQuery("subject-1", null), (first.CreatedAt, first.CaseId.ToString()), 10, ct));
        Assert.Equal(new[] { c.CaseId.ToString(), other.CaseId.ToString() }.Order(StringComparer.Ordinal), new[] { first.CaseId.ToString(), next.CaseId.ToString() });
    }
}

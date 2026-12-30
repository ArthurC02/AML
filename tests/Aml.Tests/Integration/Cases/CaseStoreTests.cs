using System.Text.Json;
using Aml.Core.Cases;
using Aml.Core.Cases.Assessment;
using Aml.Core.Cases.State;
using Aml.Core.IdentityAdjudication.DirectMatches;
using Aml.Core.SharedKernel;
using Aml.Infra.Cases.Persistence;
using Aml.Services.Ports;

namespace Aml.Tests.Integration.Cases;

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
        CaseRecord.Opened(new(new CaseId(Guid.CreateVersion7().ToString()), "subject-1", new TriggerEventId(trigger)), T0);

    [Fact]
    public async Task A_case_id_already_given_to_another_trigger_is_refused_by_name()
    {
        var ct = TestContext.Current.CancellationToken;
        var first = await _store.CreateAsync(NewCase(), ct);

        var refused = await Assert.ThrowsAsync<InvalidOperationException>(() => _store.CreateAsync(first with { TriggerEventId = new TriggerEventId("evt-2") }, ct));

        Assert.Equal($"Case {first.CaseId} is stored for another trigger event or subject.", refused.Message);
        Assert.Equal(first, await _store.GetAsync(first.CaseId, ct));
    }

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
    public async Task An_effective_revision_written_in_between_is_not_lost_to_a_late_incomplete_one()
    {
        var ct = TestContext.Current.CancellationToken;
        var opened = await _store.CreateAsync(NewCase(), ct);
        var first = opened.Next(CaseRevisions.Incomplete);
        var basis = opened.Accept(first);
        var written = basis.Next(CaseRevisions.Complete);

        Assert.True(await _store.AcceptAsync(opened, first, ct));
        Assert.True(await _store.AcceptAsync(basis, written, ct));
        Assert.False(await _store.AcceptAsync(basis, basis.Next(CaseRevisions.Incomplete), ct));

        var loaded = (await _store.GetAsync(opened.CaseId, ct))!;
        Assert.Equal((2, 2, CaseStatus.Closed), (loaded.CurrentRevision, loaded.EffectiveRevision, loaded.Status));
        Assert.Equal(basis.Accept(written), loaded);
        Assert.Equal(ScreeningAssessment.NoHit, (await _store.GetAnalysisAsync(opened.CaseId, 2, ct))!.CaseResult);
    }

    [Fact]
    public async Task A_case_is_moved_only_from_the_revision_the_change_was_based_on()
    {
        var ct = TestContext.Current.CancellationToken;
        var opened = await _store.CreateAsync(NewCase(), ct);
        var neverStored = opened.Accept(opened.Next(CaseRevisions.Complete));

        await Assert.ThrowsAsync<InvalidOperationException>(() => _store.AcceptAsync(neverStored, neverStored.Next(CaseRevisions.Complete), ct));

        Assert.Equal(opened, await _store.GetAsync(opened.CaseId, ct));
        Assert.Empty(await _store.RevisionsAsync(opened.CaseId, new(0, 10), ct));
    }

    [Fact]
    public async Task Lineage_quality_revisions_and_search_round_trip()
    {
        var ct = TestContext.Current.CancellationToken;
        var c = await _store.CreateAsync(NewCase(), ct);
        var other = await _store.CreateAsync(NewCase("evt-2"), ct);
        var lineage = new AnalysisLineage([new InputFile("a.txt", "h1")], [new ProfileUse(new("1"), AnalysisLineage.ListDatabase, 2, "h2")],
            "policy", "codes", StoredFormat.Version, "app", new DateOnly(2026, 11, 4), [new NameFrequencyUse("TW", "s.txt", 5, 100)], "weights", "score-proposal-0.4");
        var quality = new AnalysisQuality(1, 9, 3, 1, 0, 0, new Dictionary<string, int> { ["F"] = 2 });
        var stored = c.Next(CaseRevisions.Complete) with { Lineage = lineage, Quality = quality };
        var accepted = c.Accept(stored);
        Assert.True(await _store.AcceptAsync(c, stored, ct));
        Assert.True(await _store.AcceptAsync(accepted, accepted.Next(CaseRevisions.Incomplete), ct));

        var loaded = (await _store.GetAnalysisAsync(c.CaseId, 1, ct))!;
        Assert.Equal(JsonSerializer.Serialize(stored, AmlJson.Options), JsonSerializer.Serialize(loaded, AmlJson.Options));
        Assert.Equal([(1, true), (2, false)], (await _store.RevisionsAsync(c.CaseId, new(0, 10), ct)).Select(r => (r.Revision, r.Effective)));

        Assert.Equal(other.CaseId, Assert.Single(await _store.SearchAsync(new CaseQuery(null, new TriggerEventId("evt-2")), new(10), ct)).CaseId);
        var first = Assert.Single(await _store.SearchAsync(new CaseQuery("subject-1", null), new(1), ct));
        var next = Assert.Single(await _store.SearchAsync(new CaseQuery("subject-1", null), new(10, (first.CreatedAt, first.CaseId.ToString())), ct));
        Assert.Equal(new[] { c.CaseId.ToString(), other.CaseId.ToString() }.Order(StringComparer.Ordinal), new[] { first.CaseId.ToString(), next.CaseId.ToString() });
    }
}

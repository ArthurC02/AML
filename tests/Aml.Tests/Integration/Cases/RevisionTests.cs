using Aml.Core.Cases;
using Aml.Core.Cases.Assessment;
using Aml.Core.Cases.State;
using Aml.Infra.Cases.Txt;
using Aml.Services.Cases;
using Dapper;
using Microsoft.Data.Sqlite;

namespace Aml.Tests.Integration.Cases;

/// <summary>
/// Revision writes on SQLite: one-transaction writes, the comparison with the effective revision
/// after a partial one, and the schema upgrade run again.
/// </summary>
[Integration(typeof(CaseService))]
public sealed class RevisionTests : ServiceTestBase
{
    [Fact]
    public async Task A_failed_input_write_leaves_no_revision()
    {
        var ct = TestContext.Current.CancellationToken;
        var c = await _cases.CreateAsync(new CaseRecord(new CaseId("case-p2"), "s", new TriggerEventId("e"), CaseStatus.Open, 0, null, T0, T0), ct);
        await using (var conn = await _db.OpenAsync(ct))
            await conn.ExecuteAsync("CREATE TRIGGER fail_input BEFORE INSERT ON case_input BEGIN SELECT RAISE(ABORT, 'injected'); END;");

        await Assert.ThrowsAsync<SqliteException>(() =>
            _cases.AcceptAnalysisAsync(Partial(c.CaseId, 1), CaseStatus.Open, new Dictionary<string, string> { ["a"] = "x" }, ct));

        Assert.Null(await _cases.GetAnalysisAsync(c.CaseId, 1, ct));
        Assert.Equal(0, (await _cases.GetAsync(c.CaseId, ct))!.CurrentRevision);
    }

    [Fact]
    public async Task Reanalysis_after_a_partial_revision_compares_with_the_effective_one()
    {
        var ct = TestContext.Current.CancellationToken;
        var files = CaseFiles();
        var input = TxtCaseReader.ReadFiles(files);
        var c = await _caseService.CreateAsync("subject-11", new TriggerEventId("event-11"), input, ct, files);
        Assert.True(await _cases.AcceptAnalysisAsync(Partial(c.CaseId, 2), CaseStatus.InReview, files, ct));

        var after = await _caseService.ReanalyzeAsync(c.CaseId, input, ct, files);

        Assert.Equal((3, 3), (after!.CurrentRevision, after.EffectiveRevision));
        var explanation = (await _cases.GetAnalysisAsync(c.CaseId, 3, ct))!.Explanation!;
        Assert.Empty(explanation.ChangesFromPreviousRevision!); // same input as revision 1
    }

    [Fact]
    public async Task Reanalysis_when_the_only_previous_revision_is_partial_does_not_throw()
    {
        var ct = TestContext.Current.CancellationToken;
        var files = CaseFiles();
        var c = await _cases.CreateAsync(new CaseRecord(new CaseId("case-p7"), "s", new TriggerEventId("e"), CaseStatus.Open, 0, null, T0, T0), ct);
        Assert.True(await _cases.AcceptAnalysisAsync(Partial(c.CaseId, 1), CaseStatus.Open, files, ct));

        var after = await _caseService.ReanalyzeAsync(c.CaseId, TxtCaseReader.ReadFiles(files), ct, files);
        Assert.Equal(2, after!.CurrentRevision);
    }

    [Fact]
    public async Task A_partial_analysis_is_stored_but_does_not_move_the_effective_revision()
    {
        var ct = TestContext.Current.CancellationToken;
        var files = CaseFiles();
        var c = await _caseService.CreateAsync("subject-11", new TriggerEventId("event-11"), TxtCaseReader.ReadFiles(files), ct, files);
        files.Remove(ProfileName); // the candidate Profile cannot be evaluated

        var after = await _caseService.ReanalyzeAsync(c.CaseId, TxtCaseReader.ReadFiles(files), ct, files);

        Assert.Equal((2, 1), (after!.CurrentRevision, after.EffectiveRevision));
        var stored = (await _cases.GetAsync(c.CaseId, ct))!;
        Assert.Equal((2, 1), (stored.CurrentRevision, stored.EffectiveRevision));
        var partial = (await _cases.GetAnalysisAsync(c.CaseId, 2, ct))!;
        Assert.Equal(ScreeningAssessment.NotEvaluated, partial.CaseResult);
        Assert.Empty(partial.Explanation!.ChangesFromPreviousRevision!); // the pair could not be evaluated: it is not removed
    }

    [Fact]
    public async Task Upgrading_a_migrated_database_again_changes_nothing()
    {
        var ct = TestContext.Current.CancellationToken;
        var files = CaseFiles();
        var c = await _caseService.CreateAsync("subject-11", new TriggerEventId("event-11"), TxtCaseReader.ReadFiles(files), ct, files);
        async Task<(string Schema, string Journal)> SnapshotAsync()
        {
            await using var conn = await _db.OpenAsync(ct);
            var schema = await conn.QueryAsync<string>("SELECT type || ' ' || name || ' ' || COALESCE(sql, '') FROM sqlite_master ORDER BY type, name");
            var journal = await conn.QueryAsync<string>("SELECT ScriptName FROM SchemaVersions ORDER BY SchemaVersionID");
            return (string.Join('\n', schema), string.Join('\n', journal));
        }
        var before = await SnapshotAsync();

        _db.Upgrade();

        Assert.Equal(before, await SnapshotAsync());
        Assert.Equal(c, await _cases.GetAsync(c.CaseId, ct));
        Assert.NotNull(await _cases.GetAnalysisAsync(c.CaseId, 1, ct));
    }
}

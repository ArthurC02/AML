using Aml.Core.Assessment;
using Aml.Core.Cases;
using Aml.Core.CaseState;
using Aml.Core.Retrieval;
using Aml.Core.Screening;
using Aml.Infra.Html;
using Aml.Infra.Jobs;
using Aml.Infra.Persistence;
using Aml.Infra.Persistence.Repositories;
using Aml.Infra.Txt;
using Dapper;
using Microsoft.Data.Sqlite;

namespace Aml.Tests.Integration;

/// <summary>Revision numbering, one-transaction writes, WAL, deadlines and comparison with the effective revision.</summary>
public sealed class RevisionTests : ServiceTestBase
{
    [Fact]
    public async Task Two_concurrent_analyses_of_one_case_both_succeed_as_revisions_1_and_2()
    {
        var ct = TestContext.Current.CancellationToken;
        var files = CaseFiles();
        var input = TxtCaseReader.ReadFiles(files);
        var c = await _cases.CreateAsync(new CaseRecord("case-p1", "s", "e", CaseStatus.Open, 0, null, T0, T0), ct);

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
            Task.Run(() => _caseService.CreateAsync("s", "evt-race", input, ct, files), ct)));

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
        var interrupted = await _cases.CreateAsync(new CaseRecord("case-r0", "s", "evt-r0", CaseStatus.Open, 0, null, T0, T0), ct);

        var resumed = await _caseService.CreateAsync("s", "evt-r0", TxtCaseReader.ReadFiles(files), ct, files);

        Assert.Equal((interrupted.CaseId, 1), (resumed.CaseId, resumed.CurrentRevision));
    }

    [Fact]
    public async Task A_taken_revision_number_is_refused_and_nothing_is_stored()
    {
        var ct = TestContext.Current.CancellationToken;
        var c = await _cases.CreateAsync(new CaseRecord("case-p1b", "s", "e", CaseStatus.Open, 0, null, T0, T0), ct);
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
        var c = await _cases.CreateAsync(new CaseRecord($"case-taken-{taken}", "s", $"e-{taken}", CaseStatus.Open, 0, null, T0, T0), ct);
        var service = new Aml.Services.CaseService(new TakenFirst(_cases, taken), TimeProvider.System, TestDates.Taipei);

        var analysis = service.ReanalyzeAsync(c.CaseId, TxtCaseReader.ReadFiles(files), ct, files);

        if (written is { } revision) Assert.Equal(revision, (await analysis)!.CurrentRevision);
        else Assert.Equal($"Case {c.CaseId}: revision {taken} was taken by another analysis {taken} times", (await Assert.ThrowsAsync<InvalidOperationException>(() => analysis)).Message);
        Assert.Equal((written ?? taken, written is null ? 0 : 1),
            ((await _cases.GetAsync(c.CaseId, ct))!.CurrentRevision, (await _cases.RevisionsAsync(c.CaseId, ct)).Count(r => r.CaseResult != Aml.Core.Assessment.ScreeningAssessment.NotEvaluated)));
    }

    /// <summary>The Case store with another analysis writing the revision number each of the first <paramref name="times"/> writes takes.</summary>
    private sealed class TakenFirst(Aml.Core.Ports.ICaseStore inner, int times) : Aml.Core.Ports.ICaseStore
    {
        private int _taken;

        public async Task<bool> AcceptAnalysisAsync(AnalysisRecord analysis, CaseStatus status, IReadOnlyDictionary<string, string>? files, CancellationToken ct)
        {
            if (_taken++ < times) Assert.True(await inner.AcceptAnalysisAsync(Partial(analysis.CaseId, analysis.Revision), status, new Dictionary<string, string> { ["a"] = "other" }, ct));
            return await inner.AcceptAnalysisAsync(analysis, status, files, ct);
        }

        public Task<CaseRecord> CreateAsync(CaseRecord record, CancellationToken ct) => inner.CreateAsync(record, ct);
        public Task<CaseRecord?> GetAsync(string caseId, CancellationToken ct) => inner.GetAsync(caseId, ct);
        public Task<AnalysisRecord?> GetAnalysisAsync(string caseId, int revision, CancellationToken ct) => inner.GetAnalysisAsync(caseId, revision, ct);
        public Task<IReadOnlyList<RevisionLine>> RevisionsAsync(string caseId, CancellationToken ct) => inner.RevisionsAsync(caseId, ct);
        public Task<IReadOnlyList<CaseRecord>> SearchAsync(string? subjectRef, string? triggerEventId, (DateTimeOffset At, string Id)? after, int limit, CancellationToken ct) =>
            inner.SearchAsync(subjectRef, triggerEventId, after, limit, ct);
        public Task<IReadOnlyDictionary<string, string>?> LatestInputAsync(string caseId, CancellationToken ct) => inner.LatestInputAsync(caseId, ct);
        public Task<IReadOnlyList<(string CaseId, IReadOnlyDictionary<string, string> Files)>> LatestInputsAsync(CancellationToken ct) => inner.LatestInputsAsync(ct);
    }

    [Fact]
    public async Task A_failed_input_write_leaves_no_revision()
    {
        var ct = TestContext.Current.CancellationToken;
        var c = await _cases.CreateAsync(new CaseRecord("case-p2", "s", "e", CaseStatus.Open, 0, null, T0, T0), ct);
        await using (var conn = await _db.OpenAsync(ct))
            await conn.ExecuteAsync("CREATE TRIGGER fail_input BEFORE INSERT ON case_input BEGIN SELECT RAISE(ABORT, 'injected'); END;");

        await Assert.ThrowsAsync<SqliteException>(() =>
            _cases.AcceptAnalysisAsync(Partial(c.CaseId, 1), CaseStatus.Open, new Dictionary<string, string> { ["a"] = "x" }, ct));

        Assert.Null(await _cases.GetAnalysisAsync(c.CaseId, 1, ct));
        Assert.Equal(0, (await _cases.GetAsync(c.CaseId, ct))!.CurrentRevision);
    }

    [Fact]
    public async Task The_database_runs_in_wal_mode()
    {
        await using var conn = await _db.OpenAsync(TestContext.Current.CancellationToken);
        Assert.Equal("wal", await conn.ExecuteScalarAsync<string>("PRAGMA journal_mode;"));
    }

    [Fact]
    public async Task Reanalysis_after_a_partial_revision_compares_with_the_effective_one()
    {
        var ct = TestContext.Current.CancellationToken;
        var files = CaseFiles();
        var input = TxtCaseReader.ReadFiles(files);
        var c = await _caseService.CreateAsync("subject-11", "event-11", input, ct, files);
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
        var c = await _cases.CreateAsync(new CaseRecord("case-p7", "s", "e", CaseStatus.Open, 0, null, T0, T0), ct);
        Assert.True(await _cases.AcceptAnalysisAsync(Partial(c.CaseId, 1), CaseStatus.Open, files, ct));

        var after = await _caseService.ReanalyzeAsync(c.CaseId, TxtCaseReader.ReadFiles(files), ct, files);
        Assert.Equal(2, after!.CurrentRevision);
    }

    [Fact]
    public async Task A_partial_analysis_is_stored_but_does_not_move_the_effective_revision()
    {
        var ct = TestContext.Current.CancellationToken;
        var files = CaseFiles();
        var c = await _caseService.CreateAsync("subject-11", "event-11", TxtCaseReader.ReadFiles(files), ct, files);
        files.Remove(ProfileName); // the candidate Profile cannot be evaluated

        var after = await _caseService.ReanalyzeAsync(c.CaseId, TxtCaseReader.ReadFiles(files), ct, files);

        Assert.Equal((2, 1), (after!.CurrentRevision, after.EffectiveRevision));
        var stored = (await _cases.GetAsync(c.CaseId, ct))!;
        Assert.Equal((2, 1), (stored.CurrentRevision, stored.EffectiveRevision));
        Assert.Equal(ScreeningAssessment.NotEvaluated, (await _cases.GetAnalysisAsync(c.CaseId, 2, ct))!.CaseResult);
    }

    [Fact]
    public async Task Upgrading_a_migrated_database_again_changes_nothing()
    {
        var ct = TestContext.Current.CancellationToken;
        var files = CaseFiles();
        var c = await _caseService.CreateAsync("subject-11", "event-11", TxtCaseReader.ReadFiles(files), ct, files);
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

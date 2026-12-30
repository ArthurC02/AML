using Aml.Infra.Jobs;
using Aml.Infra.Persistence;
using Aml.Services.Jobs;
using Aml.Services.Ports;
using Dapper;

namespace Aml.Tests.Integration.Host;

[Integration(typeof(JobStore))]
public sealed class JobQueueTests : IDisposable
{
    private const long Full = 2, Normal = 1;

    private readonly TestDatabase _test = new();
    private readonly SqliteDatabase _db;
    private readonly JobStore _jobs;
    private static readonly DateTimeOffset T0 = new(2026, 11, 3, 0, 0, 0, TimeSpan.Zero);

    public JobQueueTests()
    {
        _db = _test.Db;
        _jobs = JobStoreExtensions.Jobs(_db);
    }

    public void Dispose() => _test.Dispose();

    [Fact]
    public async Task Claim_is_exclusive_and_idempotency_key_is_unique()
    {
        var ct = TestContext.Current.CancellationToken;
        Assert.True(await _jobs.EnqueueAsync("j1", "T", "k1", "{}", T0, ct));
        Assert.False(await _jobs.EnqueueAsync("j2", "T", "k1", "{}", T0, ct));

        Assert.Single(await _jobs.ClaimAsync("a", 10, new(T0, T0.AddMinutes(5)), ct));
        Assert.Empty(await _jobs.ClaimAsync("b", 10, new(T0, T0.AddMinutes(5)), ct));
        Assert.Equal(1, Assert.Single(await _db.JobsAsync(ct)).AttemptCount);
    }

    private Task<long> SyncModeAsync(CancellationToken ct) =>
        _db.WriteAsync(tx => tx.Connection!.ExecuteScalarAsync<long>(new CommandDefinition("PRAGMA synchronous", transaction: tx, cancellationToken: ct)), ct);

    [Fact]
    public async Task Replayable_writes_alone_commit_without_a_log_sync_and_a_durable_write_syncs_its_whole_batch()
    {
        var ct = TestContext.Current.CancellationToken;
        Assert.Equal(Full, await SyncModeAsync(ct));
        using (WriteDurability.Replayable()) Assert.Equal(Normal, await SyncModeAsync(ct));

        var release = new TaskCompletionSource();
        var holding = _db.WriteAsync(async _ => { await release.Task; return 0L; }, ct);
        Task<long> replayable;
        using (WriteDurability.Replayable()) replayable = SyncModeAsync(ct);
        var durable = SyncModeAsync(ct);
        release.SetResult();
        await holding;
        Assert.Equal((Full, Full), (await replayable, await durable));
    }

    [Fact]
    public async Task A_write_that_may_finish_a_Case_syncs_the_log_inside_a_replayable_job_and_the_job_s_other_writes_do_not()
    {
        var ct = TestContext.Current.CancellationToken;
        using var replayable = WriteDurability.Replayable();
        using (WriteDurability.Durable()) Assert.Equal(Full, await SyncModeAsync(ct));

        Assert.Equal(Normal, await SyncModeAsync(ct));
    }

    [Theory]
    [InlineData(JobTypes.AnalyzeCase, true, null)]
    [InlineData(JobTypes.AnalyzeCase, false, "{}")]
    [InlineData(JobTypes.FetchPage, true, "{}")]
    public async Task Only_a_succeeded_ANALYZE_CASE_loses_its_payload(string jobType, bool succeeds, string? payload)
    {
        var ct = TestContext.Current.CancellationToken;
        await _jobs.EnqueueAsync("j1", jobType, "k1", "{}", T0, ct);
        await _jobs.ClaimAsync("a", 1, new(T0, T0.AddMinutes(5)), ct);

        var lease = new JobLease(new("j1"), "a");
        Assert.True(succeeds ? await _jobs.CompleteAsync(lease, null, T0, ct) : await _jobs.FailAsync(lease, new("X", DeadLetter: true, T0), T0, ct));

        await using var c = await _db.OpenAsync(ct);
        Assert.Equal(payload, await c.QuerySingleAsync<string?>("SELECT payload FROM job WHERE job_id = 'j1'"));
    }
}

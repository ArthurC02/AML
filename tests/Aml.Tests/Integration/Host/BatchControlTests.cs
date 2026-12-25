using System.Reflection;
using Aml.Infra.Jobs;
using Aml.Infra.Persistence;
using Aml.Services.Jobs;
using Aml.Services.Ports;
using Dapper;

namespace Aml.Tests.Integration.Host;

/// <summary>
/// The job table and batch controls on SQLite: exclusive claim and a unique idempotency key, replayable writes and
/// their log sync, and a re-run of the dead-lettered items. The ANALYZE_CASE job's invalid input dead-lettered at once:
/// Integration/Cases/CaseAnalysisJobTests.
/// </summary>
[Integration(typeof(BatchService), typeof(JobStore))]
public sealed class BatchControlTests : IDisposable
{
    private readonly TestDatabase _test = new();
    private readonly SqliteDatabase _db;
    private readonly JobStore _jobs;
    private static readonly DateTimeOffset T0 = new(2026, 11, 3, 0, 0, 0, TimeSpan.Zero);

    public BatchControlTests()
    {
        _db = _test.Db;
        _jobs = JobStoreExtensions.Jobs(_db);
    }

    public void Dispose() => _test.Dispose();

    [Fact]
    public async Task Claim_is_exclusive_and_idempotency_key_is_unique()
    {
        var ct = TestContext.Current.CancellationToken;
        Assert.True(await _jobs.EnqueueAsync("j1", "T", "b1", "k1", "{}", T0, ct));
        Assert.False(await _jobs.EnqueueAsync("j2", "T", "b2", "k1", "{}", T0, ct));

        Assert.Single(await _jobs.ClaimAsync("a", 10, T0, T0.AddMinutes(5), ct));
        Assert.Empty(await _jobs.ClaimAsync("b", 10, T0, T0.AddMinutes(5), ct));
        Assert.Equal(1, (await _jobs.ListItemsAsync(new("b1"), ct))[0].AttemptCount);
    }

    // The columns allow NULL; a row holding one reads back as no id, as the string did, not as an exception.
    [Fact]
    public async Task A_job_stored_without_a_key_or_a_batch_reads_back_with_none()
    {
        var ct = TestContext.Current.CancellationToken;
        await _jobs.EnqueueAsync("j1", "T", "b1", "k1", "{}", T0, ct);
        await _jobs.EnqueueAsync("j2", "T", "b2", "k2", "{}", T0, ct);
        await _db.WriteAsync((c, tx) => c.ExecuteAsync(new CommandDefinition(
            "UPDATE job SET idempotency_key = NULL WHERE job_id = 'j1'; UPDATE job SET batch_id = NULL WHERE job_id = 'j2';", transaction: tx, cancellationToken: ct)), ct);

        Assert.Null(Assert.Single(await _jobs.ListItemsAsync(new("b1"), ct)).IdempotencyKey);
        var (batchId, item) = (await _jobs.GetByKeyAsync(new("k2"), ct))!.Value;
        Assert.Equal(((BatchId?)null, new JobId("j2"), new IdempotencyKey("k2")), (batchId, item.JobId, item.IdempotencyKey));
    }

    [Fact]
    public async Task Replayable_writes_alone_commit_without_a_log_sync_and_a_durable_write_syncs_its_whole_batch()
    {
        var ct = TestContext.Current.CancellationToken;
        const long Full = 2, Normal = 1;
        Task<long> SyncMode() => _db.WriteAsync((c, tx) => c.ExecuteScalarAsync<long>(new CommandDefinition("PRAGMA synchronous", transaction: tx, cancellationToken: ct)), ct);

        Assert.Equal(Full, await SyncMode());
        using (WriteDurability.Replayable()) Assert.Equal(Normal, await SyncMode());

        var release = new TaskCompletionSource();
        var holding = _db.WriteAsync(async (c, tx) => { await release.Task; return 0L; }, ct);
        Task<long> replayable;
        using (WriteDurability.Replayable()) replayable = SyncMode();
        var durable = SyncMode();
        release.SetResult();
        await holding;
        Assert.Equal((Full, Full), (await replayable, await durable));
    }

    /// <summary>A job store whose FailAsync counts its callers in, sets <see cref="AllIn"/> at the fourth, then waits for <see cref="Open"/>.</summary>
    public class GatedFail : DispatchProxy
    {
        private int _in;
        internal IJobStore Inner { get; set; } = null!;
        internal TaskCompletionSource AllIn { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal TaskCompletionSource Open { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args) =>
            targetMethod!.Name == nameof(IJobStore.FailAsync) ? HeldAsync(targetMethod, args) : targetMethod.Invoke(Inner, args);

        private async Task<bool> HeldAsync(MethodInfo targetMethod, object?[]? args)
        {
            if (Interlocked.Increment(ref _in) == 4) AllIn.TrySetResult();
            await Open.Task;
            return await (Task<bool>)targetMethod.Invoke(Inner, args)!;
        }
    }

    // pipeline-api-and-batch.md#durable-batch-execution: a succeeded ANALYZE_CASE keeps no second copy of the customer's input;
    // a dead letter keeps its payload for the rerun, and a succeeded FETCH_PAGE its own, for the page store to queue it again.
    [Theory]
    [InlineData(JobTypes.AnalyzeCase, true, null)]
    [InlineData(JobTypes.AnalyzeCase, false, "{}")]
    [InlineData(JobTypes.FetchPage, true, "{}")]
    public async Task Only_a_succeeded_ANALYZE_CASE_loses_its_payload(string jobType, bool succeeds, string? payload)
    {
        var ct = TestContext.Current.CancellationToken;
        await _jobs.EnqueueAsync("j1", jobType, "b1", "k1", "{}", T0, ct);
        await _jobs.ClaimAsync("a", 1, T0, T0.AddMinutes(5), ct);

        Assert.True(succeeds ? await _jobs.CompleteAsync(new("j1"), "a", null, null, T0, ct) : await _jobs.FailAsync(new("j1"), "a", true, "X", T0, T0, ct));

        await using var c = await _db.OpenAsync(ct);
        Assert.Equal(payload, await c.QuerySingleAsync<string?>("SELECT payload FROM job WHERE job_id = 'j1'"));
    }

    [Fact]
    public async Task Rerun_requeues_only_the_dead_lettered_items_of_the_batch()
    {
        var ct = TestContext.Current.CancellationToken;
        for (var i = 1; i <= 4; i++) await _jobs.EnqueueAsync($"j{i}", "T", "b1", $"k{i}", "{}", T0.AddSeconds(i), ct);
        await _jobs.EnqueueAsync("other", "T", "b2", "k-other", "{}", T0, ct);
        await _jobs.ClaimAsync("a", 3, T0.AddMinutes(1), T0.AddMinutes(5), ct); // "other", j1, j2
        await _jobs.FailAsync(new("other"), "a", true, "X", T0, T0.AddMinutes(1), ct);
        await _jobs.CompleteAsync(new("j1"), "a", new CaseId("c1"), 1, T0.AddMinutes(1), ct);
        await _jobs.FailAsync(new("j2"), "a", true, "X", T0, T0.AddMinutes(1), ct);
        await _jobs.ClaimAsync("a", 1, T0.AddMinutes(1), T0.AddMinutes(5), ct); // j3 stays RUNNING, j4 PENDING

        Assert.Equal(1, await _jobs.RerunAsync(new("b1"), T0.AddMinutes(2), ct));

        Assert.Equal(
            [(JobStatus.Succeeded, 1, null), (JobStatus.Pending, 0, null), (JobStatus.Running, 1, null), (JobStatus.Pending, 0, null)],
            (await _jobs.ListItemsAsync(new("b1"), ct)).Select(i => (i.Status, i.AttemptCount, i.ErrorCode)));
        var other = Assert.Single(await _jobs.ListItemsAsync(new("b2"), ct));
        Assert.Equal((JobStatus.DeadLetter, 1, "X"), (other.Status, other.AttemptCount, other.ErrorCode));
    }
}

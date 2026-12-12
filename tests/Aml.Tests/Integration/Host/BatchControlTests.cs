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
        Assert.Equal(1, (await _jobs.ListItemsAsync("b1", ct))[0].AttemptCount);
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

    [Fact]
    public async Task Rerun_requeues_only_the_dead_lettered_items_of_the_batch()
    {
        var ct = TestContext.Current.CancellationToken;
        for (var i = 1; i <= 4; i++) await _jobs.EnqueueAsync($"j{i}", "T", "b1", $"k{i}", "{}", T0.AddSeconds(i), ct);
        await _jobs.EnqueueAsync("other", "T", "b2", "k-other", "{}", T0, ct);
        await _jobs.ClaimAsync("a", 3, T0.AddMinutes(1), T0.AddMinutes(5), ct); // "other", j1, j2
        await _jobs.FailAsync("other", "a", true, "X", T0, T0.AddMinutes(1), ct);
        await _jobs.CompleteAsync("j1", "a", "c1", 1, T0.AddMinutes(1), ct);
        await _jobs.FailAsync("j2", "a", true, "X", T0, T0.AddMinutes(1), ct);
        await _jobs.ClaimAsync("a", 1, T0.AddMinutes(1), T0.AddMinutes(5), ct); // j3 stays RUNNING, j4 PENDING

        Assert.Equal(1, await _jobs.RerunAsync("b1", T0.AddMinutes(2), ct));

        Assert.Equal(
            [(JobStatus.Succeeded, 1, null), (JobStatus.Pending, 0, null), (JobStatus.Running, 1, null), (JobStatus.Pending, 0, null)],
            (await _jobs.ListItemsAsync("b1", ct)).Select(i => (i.Status, i.AttemptCount, i.ErrorCode)));
        var other = Assert.Single(await _jobs.ListItemsAsync("b2", ct));
        Assert.Equal((JobStatus.DeadLetter, 1, "X"), (other.Status, other.AttemptCount, other.ErrorCode));
    }
}

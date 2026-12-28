using Aml.Infra.Jobs;
using Aml.Services.Cases.CaseJobs;
using Aml.Services.Jobs;
using Aml.Services.Ports;
using Dapper;

namespace Aml.Tests.Architecture.Host;

[Architecture(typeof(JobDispatcher), typeof(JobStore))]
public sealed class JobLeaseTests : ServiceTestBase
{
    [Fact]
    public async Task Only_the_lease_owner_can_renew_complete_or_fail()
    {
        var ct = TestContext.Current.CancellationToken;
        await _jobs.EnqueueAsync("j1", "T", "b1", "k1", "{}", T0, ct);
        await _jobs.ClaimAsync("a", 1, new(T0, T0.AddMinutes(1)), ct);
        var notHeld = new JobLease(new("j1"), "b");
        Assert.False(await _jobs.RenewLeaseAsync(notHeld, T0.AddMinutes(5), ct));
        Assert.False(await _jobs.CompleteAsync(notHeld, new(new CaseId("c"), 1), T0, ct));
        Assert.False(await _jobs.FailAsync(notHeld, new("X", DeadLetter: true, T0), T0, ct));
        Assert.Null(await _jobs.ReleaseAsync(notHeld, new(5, 3), T0, ct));
        Assert.True(await _jobs.RenewLeaseAsync(new(new("j1"), "a"), T0.AddMinutes(5), ct));
        Assert.Equal((0, 0), await _jobs.ReclaimExpiredAsync(3, T0.AddMinutes(2), T0.AddMinutes(2), ct));
    }

    [Theory]
    [InlineData(0, 0)]
    [InlineData(1, 1)]
    public async Task A_lease_is_reclaimed_only_after_its_expiry(long ticksPast, int reclaimed)
    {
        var ct = TestContext.Current.CancellationToken;
        await _jobs.EnqueueAsync("j1", "T", "b1", "k1", "{}", T0, ct);
        Assert.Single(await _jobs.ClaimAsync("a", 1, new(T0, T0.AddMinutes(1)), ct));

        var now = T0.AddMinutes(1).AddTicks(ticksPast);
        Assert.Equal((reclaimed, 0), await _jobs.ReclaimExpiredAsync(3, now, now, ct));
        Assert.Equal(reclaimed == 1 ? JobStatus.Pending : JobStatus.Running, Assert.Single(await _jobs.ListItemsAsync(new("b1"), ct)).Status);
    }

    [Fact]
    public async Task A_reclaimed_job_waits_for_its_retry_time_and_past_its_attempts_is_a_dead_letter_a_rerun_resets()
    {
        var ct = TestContext.Current.CancellationToken;
        await _jobs.EnqueueAsync("j1", "T", "b1", "k1", "{}", T0, ct);
        await _jobs.ClaimAsync("dead-worker", 1, new(T0, T0.AddMinutes(1)), ct);
        Assert.Equal((1, 0), await _jobs.ReclaimExpiredAsync(maxAttempts: 2, T0.AddMinutes(2), retryAt: T0.AddMinutes(2.5), ct));

        Assert.Empty(await _jobs.ClaimAsync("next-worker", 1, new(T0.AddMinutes(2.4), T0.AddMinutes(3)), ct));
        Assert.Single(await _jobs.ClaimAsync("dead-worker", 1, new(T0.AddMinutes(2.5), T0.AddMinutes(3)), ct));
        Assert.Equal((0, 1), await _jobs.ReclaimExpiredAsync(maxAttempts: 2, T0.AddMinutes(4), T0.AddMinutes(4), ct));
        var item = Assert.Single(await _jobs.ListItemsAsync(new("b1"), ct));
        Assert.Equal((JobStatus.DeadLetter, JobOutcome.LeaseExpired), (item.Status, item.ErrorCode));

        Assert.Equal(1, await _jobs.RerunAsync(new("b1"), T0.AddMinutes(5), ct));
        item = Assert.Single(await _jobs.ListItemsAsync(new("b1"), ct));
        Assert.Equal((JobStatus.Pending, 0, null), (item.Status, item.AttemptCount, item.ErrorCode));
    }

    [Fact]
    public async Task Each_claim_has_its_own_lease_owner_so_a_stale_attempt_in_the_same_process_is_shut_out()
    {
        var ct = TestContext.Current.CancellationToken;
        await using (var conn = await _db.OpenAsync(ct))
            await conn.ExecuteAsync("""
                CREATE TABLE claim_owner (job_id TEXT, owner TEXT);
                CREATE TRIGGER record_claim AFTER UPDATE OF status ON job WHEN NEW.status = 'RUNNING'
                BEGIN INSERT INTO claim_owner VALUES (NEW.job_id, NEW.lease_owner); END;
                """);
        var dispatcher = Dispatcher();
        await _jobs.EnqueueAsync("j1", "T", "b1", "k1", "{}", T0, ct);
        await _jobs.EnqueueAsync("j2", "T", "b1", "k2", "{}", T0, ct);
        await dispatcher.RunOnceAsync(ct);
        await _jobs.RerunAsync(new("b1"), T0, ct);
        await dispatcher.RunOnceAsync(ct);

        await using var check = await _db.OpenAsync(ct);
        var owners = (await check.QueryAsync<(string JobId, string Owner)>("SELECT job_id, owner FROM claim_owner ORDER BY rowid")).ToList();
        Assert.Equal(["j1", "j2", "j1", "j2"], owners.Select(o => o.JobId));
        Assert.Equal(2, owners.Select(o => o.Owner).Distinct().Count());
    }

    [Theory]
    [InlineData(1, "DEAD_LETTER", JobOutcome.LeaseExpired)]
    [InlineData(2, "RECLAIMED", null)]
    public async Task A_lease_reclaimed_past_its_attempts_is_counted_once_as_a_dead_letter(int maxAttempts, string outcome, string? errorCode)
    {
        var ct = TestContext.Current.CancellationToken;
        await _jobs.EnqueueAsync("j1", "T", "b1", "k1", "{}", T0, ct);
        Assert.Single(await _jobs.ClaimAsync("dead-worker", 1, new(T0, T0.AddMinutes(1)), ct));
        var clock = new ManualTimeProvider(T0.AddMinutes(2));
        var dispatcher = new JobDispatcher(_jobs, new BatchOptions { MaxAttempts = maxAttempts }, clock, TestCases.AnalysisJob(_db, _caseService));
        using var attempts = new FlowMeasurements("aml.job.attempts");

        Assert.Equal(0, await dispatcher.RunOnceAsync(ct));
        Assert.Equal(0, await dispatcher.RunOnceAsync(ct));

        Assert.Equal([(1L, outcome, errorCode)], attempts.Seen.Select(m => (m.Value, (string)m.Tags["outcome"]!, (string?)m.Tags.GetValueOrDefault("error_code"))));
        var item = Assert.Single(await _jobs.ListItemsAsync(new("b1"), ct));
        Assert.Equal(maxAttempts == 1 ? JobStatus.DeadLetter : JobStatus.Pending, item.Status);
    }

    [Fact]
    public async Task A_job_another_worker_claimed_after_the_list_was_read_is_not_claimed_again()
    {
        var ct = TestContext.Current.CancellationToken;
        await _jobs.EnqueueAsync("j1", "T", "b1", "k1", "{}", T0, ct);
        await _jobs.EnqueueAsync("j2", "T", "b1", "k2", "{}", T0.AddSeconds(1), ct);
        await using (var conn = await _db.OpenAsync(ct))
            await conn.ExecuteAsync("""
                CREATE TRIGGER other_worker AFTER UPDATE OF status ON job WHEN NEW.job_id = 'j1' AND NEW.status = 'RUNNING'
                BEGIN UPDATE job SET status = 'RUNNING', lease_owner = 'b', lease_expiry = NEW.lease_expiry, attempt_count = attempt_count + 1 WHERE job_id = 'j2'; END;
                """);

        var claimed = await _jobs.ClaimAsync("a", 2, new(T0.AddMinutes(1), T0.AddMinutes(5)), ct);

        Assert.Equal([new JobId("j1")], claimed.Select(j => j.JobId));
        Assert.All(await _jobs.ListItemsAsync(new("b1"), ct), i => Assert.Equal((JobStatus.Running, 1), (i.Status, i.AttemptCount)));
        Assert.False(await _jobs.RenewLeaseAsync(new(new("j2"), "a"), T0.AddMinutes(6), ct));
        Assert.True(await _jobs.RenewLeaseAsync(new(new("j2"), "b"), T0.AddMinutes(6), ct));
    }

    [Fact]
    public async Task A_job_that_lost_its_lease_before_writing_stores_no_revision()
    {
        var ct = TestContext.Current.CancellationToken;
        var queue = new ScriptedQueue(_jobs, leaseLost: true);
        var dispatcher = new JobDispatcher(queue, new BatchOptions { RetryDelay = TimeSpan.Zero }, TimeProvider.System,
            TestCases.AnalysisJob(_db, _caseService));
        var b = await new BatchService(queue, TimeProvider.System).SubmitAsync([new BatchItemRequest("subject-11", "event-11", CaseFiles())], ct);

        Assert.Equal(1, await dispatcher.RunOnceAsync(ct));

        var item = Assert.Single(await _jobs.ListItemsAsync(b.BatchId, ct));
        Assert.Equal((JobStatus.Pending, 1, null), (item.Status, item.AttemptCount, item.AnalysisRevision));
        await using var conn = await _db.OpenAsync(ct);
        Assert.Equal(0, await conn.ExecuteScalarAsync<long>("SELECT COUNT(*) FROM case_analysis"));
        Assert.Equal(0, await conn.ExecuteScalarAsync<long>("SELECT current_revision FROM aml_case"));
    }
}

using System.Reflection;
using Aml.Infra.Jobs;
using Aml.Infra.Persistence;
using Aml.Infra.Cases.Persistence;
using Aml.Infra.Cases.Txt;
using Aml.Services.Cases;
using Aml.Services.Jobs;
using Aml.Services.Ports;
using Dapper;

namespace Aml.Tests.Integration.Cases;

/// <summary>Job table contract and batch controls: exclusive claim, idempotency, retry budget, dead-letter, lease reclaim, re-run.</summary>
public sealed class BatchTests : IDisposable
{
    private readonly TestDatabase _test = new();
    private readonly SqliteDatabase _db;
    private readonly JobStore _jobs;
    private static readonly DateTimeOffset T0 = new(2026, 11, 3, 0, 0, 0, TimeSpan.Zero);

    public BatchTests()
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
    public async Task Expired_lease_returns_to_queue_then_dead_letters_and_rerun_resets()
    {
        var ct = TestContext.Current.CancellationToken;
        await _jobs.EnqueueAsync("j1", "T", "b1", "k1", "{}", T0, ct);
        await _jobs.ClaimAsync("dead-worker", 1, T0, T0.AddMinutes(1), ct);

        Assert.Equal((1, 0), await _jobs.ReclaimExpiredAsync(maxAttempts: 2, T0.AddMinutes(2), retryAt: T0.AddMinutes(2.5), ct));
        Assert.Equal(JobStatus.Pending, (await _jobs.ListItemsAsync("b1", ct))[0].Status);

        // Not claimable before its retry delay: a job that took its worker down does not take down the next one at once.
        Assert.Empty(await _jobs.ClaimAsync("next-worker", 1, T0.AddMinutes(2.4), T0.AddMinutes(3), ct));
        await _jobs.ClaimAsync("dead-worker", 1, T0.AddMinutes(2.5), T0.AddMinutes(3), ct); // attempt 2 of 2
        Assert.Equal((0, 1), await _jobs.ReclaimExpiredAsync(maxAttempts: 2, T0.AddMinutes(4), T0.AddMinutes(4), ct));
        var item = (await _jobs.ListItemsAsync("b1", ct))[0];
        Assert.Equal((JobStatus.DeadLetter, BatchService.LeaseExpired), (item.Status, item.ErrorCode));

        Assert.Equal(1, await _jobs.RerunAsync("b1", T0.AddMinutes(5), ct));
        item = (await _jobs.ListItemsAsync("b1", ct))[0];
        Assert.Equal((JobStatus.Pending, 0, null), (item.Status, item.AttemptCount, item.ErrorCode));
    }

    [Fact]
    public async Task Concurrent_writes_commit_together_and_a_failing_write_is_undone_alone()
    {
        var ct = TestContext.Current.CancellationToken;
        // A write that holds the writer slot until released, so everything queued after it commits as one later batch.
        var release = new TaskCompletionSource();
        var holding = _db.WriteAsync(async (c, tx) => { await release.Task; return 0; }, ct);
        var first = _db.WriteAsync((c, tx) => Task.FromResult(tx), ct);
        var writes = Enumerable.Range(0, 40).Select(i => _jobs.EnqueueAsync($"j{i}", "T", "b1", $"k{i}", "{}", T0, ct)).ToList();
        var failing = _db.WriteAsync<int>(async (c, tx) =>
        {
            await c.ExecuteAsync(new CommandDefinition(_db.Sql["Job.Enqueue"],
                new { jobId = "bad", jobType = "T", batchId = "b1", idempotencyKey = "bad", payload = "{}", now = T0.UtcDateTime.ToString("O") }, tx, cancellationToken: ct));
            throw new InvalidOperationException("fails after its insert");
        }, ct);
        var duplicates = _jobs.EnqueueAsync([new NewJob("d1", "T", "b1", "k0", "{}"), new NewJob("d2", "T", "b1", "dk", "{}"), new NewJob("d3", "T", "b1", "dk", "{}")], T0, ct);
        var last = _db.WriteAsync((c, tx) => Task.FromResult(tx), ct);
        release.SetResult();

        await holding;
        Assert.Same(await first, await last); // one transaction, one commit
        Assert.All(await Task.WhenAll(writes), Assert.True);
        await Assert.ThrowsAsync<InvalidOperationException>(() => failing);
        var queued = await duplicates;
        var items = await _jobs.ListItemsAsync("b1", ct);
        Assert.Equal(41, items.Count);
        Assert.DoesNotContain(items, j => j.JobId == "bad");
        Assert.Equal(["d2"], queued); // writes run in the order they were queued: j0 already holds k0, and dk is queued once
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

    private sealed class UnavailableStore : ICaseStore
    {
        public Task<Aml.Core.Cases.State.CaseRecord> CreateAsync(Aml.Core.Cases.State.CaseRecord record, CancellationToken ct) => throw new TimeoutException("database unavailable");
        public Task<Aml.Core.Cases.State.CaseRecord?> GetAsync(string caseId, CancellationToken ct) => throw new NotSupportedException();
        public Task<bool> AcceptAnalysisAsync(Aml.Core.Cases.State.AnalysisRecord analysis, Aml.Core.Cases.CaseStatus status, IReadOnlyDictionary<string, string>? files, CancellationToken ct) => throw new NotSupportedException();
        public Task<Aml.Core.Cases.State.AnalysisRecord?> GetAnalysisAsync(string caseId, int revision, CancellationToken ct) => throw new NotSupportedException();
        public Task<IReadOnlyList<Aml.Core.Cases.State.RevisionLine>> RevisionsAsync(string caseId, CancellationToken ct) => throw new NotSupportedException();
        public Task<IReadOnlyList<Aml.Core.Cases.State.CaseRecord>> SearchAsync(string? subjectRef, string? triggerEventId, (DateTimeOffset At, string Id)? after, int limit, CancellationToken ct) => throw new NotSupportedException();
        public Task<IReadOnlyDictionary<string, string>?> LatestInputAsync(string caseId, CancellationToken ct) => throw new NotSupportedException();
    }

    private static BatchItemRequest Item(string file) => new("s1", "e1", new Dictionary<string, string> { [file] = "" });

    [Fact]
    public async Task Invalid_input_dead_letters_at_once_and_duplicates_are_not_queued()
    {
        var ct = TestContext.Current.CancellationToken;
        var cases = new CaseService(new CaseStore(_db), TimeProvider.System, TestDates.Taipei, "test");
        var batch = new BatchService(_jobs, new BatchOptions(), TimeProvider.System, new CaseAnalysisJob(cases, _ => null)); // unusable files

        var b = await batch.SubmitAsync([Item("a.txt")], ct);
        Assert.Equal(1, await batch.RunOnceAsync(ct));
        var item = (await batch.GetAsync(b.BatchId, ct))!.Items[0];
        Assert.Equal((JobStatus.DeadLetter, CaseAnalysisJob.InvalidInput, 1), (item.Status, item.ErrorCode, item.AttemptCount));

        var again = await batch.SubmitAsync([Item("a.txt")], ct);
        Assert.Equal((0, "ANALYZE_CASE:2:e1:s1"), (again.Queued, Assert.Single(again.Duplicates)));

        // A ':' inside a ref does not make two alerts read as one.
        var colons = await batch.SubmitAsync([new BatchItemRequest("c", "a:b", Item("a.txt").Files), new BatchItemRequest("b:c", "a", Item("a.txt").Files)], ct);
        Assert.Equal((2, 0), (colons.Queued, colons.Duplicates.Count));

        // The way forward: the fixed files create the Case directly; no Case row was left behind.
        var files = GoldenCaseFiles.Read("GC-11");
        var (created, inserted) = await cases.CreateOrGetAsync("s1", "e1", TxtCaseReader.ReadFiles(files), ct, files);
        Assert.Equal((true, 1), (inserted, created.CurrentRevision));
    }

    // pipeline-api-and-batch.md: only unusable input (the reader's CaseInputException, null here) is INVALID_INPUT. A reader
    // that fails with a type outside the layout-mismatch set has a bug: the attempt fails as EXCEPTION:<type> and is
    // retried, then dead-lettered under that code.
    [Fact]
    public async Task A_reader_that_throws_is_retried_as_an_exception_not_dead_lettered_as_invalid_input()
    {
        var ct = TestContext.Current.CancellationToken;
        var batch = new BatchService(_jobs, new BatchOptions { MaxAttempts = 2, RetryDelay = TimeSpan.Zero }, TimeProvider.System,
            new CaseAnalysisJob(new CaseService(new CaseStore(_db), TimeProvider.System, TestDates.Taipei, "test"), _ => throw new NotSupportedException("reader bug")));
        var b = await batch.SubmitAsync([Item("a.txt")], ct);

        Assert.Equal(1, await batch.RunOnceAsync(ct));
        var first = Assert.Single((await batch.GetAsync(b.BatchId, ct))!.Items);
        Assert.Equal((JobStatus.Pending, "EXCEPTION:NotSupportedException", 1), (first.Status, first.ErrorCode, first.AttemptCount));

        Assert.Equal(1, await batch.RunOnceAsync(ct));
        var last = Assert.Single((await batch.GetAsync(b.BatchId, ct))!.Items);
        Assert.Equal((JobStatus.DeadLetter, "EXCEPTION:NotSupportedException", 2), (last.Status, last.ErrorCode, last.AttemptCount));
    }

    [Fact]
    public async Task Claimed_jobs_run_at_the_same_time_up_to_MaxWorkers()
    {
        var ct = TestContext.Current.CancellationToken;
        // Each job's outcome write waits, without holding a thread, until the test opens the gate; the test opens it only once
        // all four are waiting there, so all four were in flight at once. Run one after another, only the first would get there.
        var store = DispatchProxy.Create<IJobStore, GatedFail>();
        var gate = (GatedFail)(object)store;
        gate.Inner = _jobs;
        var clock = new ManualTimeProvider(T0);
        var batch = new BatchService(store, new BatchOptions { MaxWorkers = 4 }, clock,
            new CaseAnalysisJob(new CaseService(new CaseStore(_db), clock, TestDates.Taipei, "test"), _ => null));
        var submitted = await batch.SubmitAsync([.. Enumerable.Range(1, 4).Select(i => new BatchItemRequest("s1", $"e{i}", new Dictionary<string, string>()))], ct);

        var run = batch.RunOnceAsync(ct);
        try
        {
            await gate.AllIn.Task.WaitAsync(TimeSpan.FromSeconds(30), ct); // only bounds the hang of a regression; nothing waits on the clock to pass
        }
        finally
        {
            gate.Open.TrySetResult();
        }
        Assert.Equal(4, await run);
        Assert.All(await _jobs.ListItemsAsync(submitted.BatchId, ct), j => Assert.Equal((JobStatus.DeadLetter, CaseAnalysisJob.InvalidInput), (j.Status, j.ErrorCode)));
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
    public async Task Transient_failures_retry_until_the_budget_is_spent()
    {
        var ct = TestContext.Current.CancellationToken;
        var input = Aml.Infra.Cases.Txt.TxtCaseReader.Read(Unit.Cases.GoldenCaseTests.Folder("GC-01"));
        var batch = new BatchService(_jobs, new BatchOptions { MaxAttempts = 2, RetryDelay = TimeSpan.Zero }, TimeProvider.System,
            new CaseAnalysisJob(new CaseService(new UnavailableStore(), TimeProvider.System, TestDates.Taipei, "test"), _ => input));

        var b = await batch.SubmitAsync([Item("a.txt")], ct);
        await batch.RunOnceAsync(ct);
        var item = (await batch.GetAsync(b.BatchId, ct))!.Items[0];
        Assert.Equal((JobStatus.Pending, "EXCEPTION:TimeoutException", 1), (item.Status, item.ErrorCode, item.AttemptCount));

        await batch.RunOnceAsync(ct);
        item = (await batch.GetAsync(b.BatchId, ct))!.Items[0];
        Assert.Equal((JobStatus.DeadLetter, 2), (item.Status, item.AttemptCount));
        Assert.Equal(0, await batch.RunOnceAsync(ct));
    }

    [Fact]
    public async Task A_failed_job_is_not_claimable_before_its_backoff_has_passed()
    {
        var ct = TestContext.Current.CancellationToken;
        var input = Aml.Infra.Cases.Txt.TxtCaseReader.Read(Unit.Cases.GoldenCaseTests.Folder("GC-01"));
        var clock = new ManualTimeProvider(T0);
        var batch = new BatchService(_jobs, new BatchOptions { MaxAttempts = 3, RetryDelay = TimeSpan.FromSeconds(10) }, clock,
            new CaseAnalysisJob(new CaseService(new UnavailableStore(), clock, TestDates.Taipei, "test"), _ => input));
        var b = await batch.SubmitAsync([Item("a.txt")], ct);
        Assert.Equal(1, await batch.RunOnceAsync(ct));

        // Backoff doubles: 10 s after attempt 1, 20 s after attempt 2.
        foreach (var delay in new[] { TimeSpan.FromSeconds(10), TimeSpan.FromSeconds(20) })
        {
            clock.Advance(delay - TimeSpan.FromMilliseconds(1));
            Assert.Equal(0, await batch.RunOnceAsync(ct));
            clock.Advance(TimeSpan.FromMilliseconds(1));
            Assert.Equal(1, await batch.RunOnceAsync(ct));
        }

        var item = (await batch.GetAsync(b.BatchId, ct))!.Items[0];
        Assert.Equal((JobStatus.DeadLetter, 3), (item.Status, item.AttemptCount));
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

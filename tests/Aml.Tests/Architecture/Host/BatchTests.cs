using System.Reflection;
using Aml.Infra.Jobs;
using Aml.Infra.Persistence;
using Aml.Infra.Cases.Persistence;
using Aml.Services.Cases;
using Aml.Services.Cases.CaseJobs;
using Aml.Services.Jobs;
using Aml.Services.Ports;
using Dapper;

namespace Aml.Tests.Architecture.Host;

/// <summary>
/// Batch controls on the job table: lease reclaim, dead-letter and re-run, concurrent writes, retries of a failing
/// reader, MaxWorkers, the retry budget and the back-off.
/// </summary>
[Architecture(typeof(JobDispatcher), typeof(JobOutcomeRecorder), typeof(JobStore))]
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
    public async Task Expired_lease_returns_to_queue_then_dead_letters_and_rerun_resets()
    {
        var ct = TestContext.Current.CancellationToken;
        await _jobs.EnqueueAsync("j1", "T", "b1", "k1", "{}", T0, ct);
        await _jobs.ClaimAsync("dead-worker", 1, T0, T0.AddMinutes(1), ct);

        Assert.Equal((1, 0), await _jobs.ReclaimExpiredAsync(maxAttempts: 2, T0.AddMinutes(2), retryAt: T0.AddMinutes(2.5), ct));
        Assert.Equal(JobStatus.Pending, (await _jobs.ListItemsAsync(new("b1"), ct))[0].Status);

        // Not claimable before its retry delay: a job that took its worker down does not take down the next one at once.
        Assert.Empty(await _jobs.ClaimAsync("next-worker", 1, T0.AddMinutes(2.4), T0.AddMinutes(3), ct));
        await _jobs.ClaimAsync("dead-worker", 1, T0.AddMinutes(2.5), T0.AddMinutes(3), ct); // attempt 2 of 2
        Assert.Equal((0, 1), await _jobs.ReclaimExpiredAsync(maxAttempts: 2, T0.AddMinutes(4), T0.AddMinutes(4), ct));
        var item = (await _jobs.ListItemsAsync(new("b1"), ct))[0];
        Assert.Equal((JobStatus.DeadLetter, JobOutcome.LeaseExpired), (item.Status, item.ErrorCode));

        Assert.Equal(1, await _jobs.RerunAsync(new("b1"), T0.AddMinutes(5), ct));
        item = (await _jobs.ListItemsAsync(new("b1"), ct))[0];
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
        var duplicates = _jobs.EnqueueAsync([new NewJob(new("d1"), "T", new("b1"), new("k0"), "{}"), new NewJob(new("d2"), "T", new("b1"), new("dk"), "{}"), new NewJob(new("d3"), "T", new("b1"), new("dk"), "{}")], T0, ct);
        var last = _db.WriteAsync((c, tx) => Task.FromResult(tx), ct);
        release.SetResult();

        await holding;
        Assert.Same(await first, await last); // one transaction, one commit
        Assert.All(await Task.WhenAll(writes), Assert.True);
        await Assert.ThrowsAsync<InvalidOperationException>(() => failing);
        var queued = await duplicates;
        var items = await _jobs.ListItemsAsync(new("b1"), ct);
        Assert.Equal(41, items.Count);
        Assert.DoesNotContain(items, j => j.JobId == new JobId("bad"));
        Assert.Equal([new JobId("d2")], queued); // writes run in the order they were queued: j0 already holds k0, and dk is queued once
    }

    private sealed class UnavailableStore : ICaseStore
    {
        public Task<Aml.Core.Cases.State.CaseRecord> CreateAsync(Aml.Core.Cases.State.CaseRecord record, CancellationToken ct) => throw new TimeoutException("database unavailable");
        public Task<Aml.Core.Cases.State.CaseRecord?> GetAsync(CaseId caseId, CancellationToken ct) => throw new NotSupportedException();
        public Task<bool> AcceptAnalysisAsync(Aml.Core.Cases.State.AnalysisRecord analysis, Aml.Core.Cases.CaseStatus status, IReadOnlyDictionary<string, string>? files, CancellationToken ct) => throw new NotSupportedException();
        public Task<Aml.Core.Cases.State.AnalysisRecord?> GetAnalysisAsync(CaseId caseId, int revision, CancellationToken ct) => throw new NotSupportedException();
        public Task<IReadOnlyList<Aml.Core.Cases.State.RevisionLine>> RevisionsAsync(CaseId caseId, CancellationToken ct) => throw new NotSupportedException();
        public Task<IReadOnlyList<Aml.Core.Cases.State.CaseRecord>> SearchAsync(string? subjectRef, Aml.Core.Cases.TriggerEventId? triggerEventId, (DateTimeOffset At, string Id)? after, int limit, CancellationToken ct) => throw new NotSupportedException();
        public Task<IReadOnlyDictionary<string, string>?> LatestInputAsync(CaseId caseId, CancellationToken ct) => throw new NotSupportedException();
    }

    private static BatchItemRequest Item(string file) => new("s1", "e1", new Dictionary<string, string> { [file] = "" });

    // pipeline-api-and-batch.md: only unusable input (the reader's CaseInputException) is INVALID_INPUT. A reader
    // that fails with a type outside the layout-mismatch set has a bug: the attempt fails as EXCEPTION:<type> and is
    // retried, then dead-lettered under that code.
    [Fact]
    public async Task A_reader_that_throws_is_retried_as_an_exception_not_dead_lettered_as_invalid_input()
    {
        var ct = TestContext.Current.CancellationToken;
        var dispatcher = new JobDispatcher(_jobs, new BatchOptions { MaxAttempts = 2, RetryDelay = TimeSpan.Zero }, TimeProvider.System,
            new CaseAnalysisJob(new CaseService(new CaseStore(_db), TimeProvider.System, TestDates.Taipei, "test", new ProfileLineage(FakeProfileExports.AsIs)), new FakeCaseInputFiles(_ => throw new NotSupportedException("reader bug"))));
        var batch = new BatchService(_jobs, TimeProvider.System);
        var b = await batch.SubmitAsync([Item("a.txt")], ct);

        Assert.Equal(1, await dispatcher.RunOnceAsync(ct));
        var first = Assert.Single((await batch.GetAsync(b.BatchId, ct))!.Items);
        Assert.Equal((JobStatus.Pending, "EXCEPTION:NotSupportedException", 1), (first.Status, first.ErrorCode, first.AttemptCount));

        Assert.Equal(1, await dispatcher.RunOnceAsync(ct));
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
        var dispatcher = new JobDispatcher(store, new BatchOptions { MaxWorkers = 4 }, clock,
            new CaseAnalysisJob(new CaseService(new CaseStore(_db), clock, TestDates.Taipei, "test", new ProfileLineage(FakeProfileExports.AsIs)), FakeCaseInputFiles.Unusable));
        var submitted = await new BatchService(store, clock).SubmitAsync([.. Enumerable.Range(1, 4).Select(i => new BatchItemRequest("s1", $"e{i}", new Dictionary<string, string>()))], ct);

        var run = dispatcher.RunOnceAsync(ct);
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
        var input = Aml.Infra.Cases.Txt.TxtCaseReader.Read(GoldenCaseFiles.Folder("GC-01"));
        var dispatcher = new JobDispatcher(_jobs, new BatchOptions { MaxAttempts = 2, RetryDelay = TimeSpan.Zero }, TimeProvider.System,
            new CaseAnalysisJob(new CaseService(new UnavailableStore(), TimeProvider.System, TestDates.Taipei, "test", new ProfileLineage(FakeProfileExports.AsIs)), new FakeCaseInputFiles(_ => input)));
        var batch = new BatchService(_jobs, TimeProvider.System);

        var b = await batch.SubmitAsync([Item("a.txt")], ct);
        await dispatcher.RunOnceAsync(ct);
        var item = (await batch.GetAsync(b.BatchId, ct))!.Items[0];
        Assert.Equal((JobStatus.Pending, "EXCEPTION:TimeoutException", 1), (item.Status, item.ErrorCode, item.AttemptCount));

        await dispatcher.RunOnceAsync(ct);
        item = (await batch.GetAsync(b.BatchId, ct))!.Items[0];
        Assert.Equal((JobStatus.DeadLetter, 2), (item.Status, item.AttemptCount));
        Assert.Equal(0, await dispatcher.RunOnceAsync(ct));
    }

    [Fact]
    public async Task A_failed_job_is_not_claimable_before_its_backoff_has_passed()
    {
        var ct = TestContext.Current.CancellationToken;
        var input = Aml.Infra.Cases.Txt.TxtCaseReader.Read(GoldenCaseFiles.Folder("GC-01"));
        var clock = new ManualTimeProvider(T0);
        var dispatcher = new JobDispatcher(_jobs, new BatchOptions { MaxAttempts = 3, RetryDelay = TimeSpan.FromSeconds(10) }, clock,
            new CaseAnalysisJob(new CaseService(new UnavailableStore(), clock, TestDates.Taipei, "test", new ProfileLineage(FakeProfileExports.AsIs)), new FakeCaseInputFiles(_ => input)));
        var batch = new BatchService(_jobs, clock);
        var b = await batch.SubmitAsync([Item("a.txt")], ct);
        Assert.Equal(1, await dispatcher.RunOnceAsync(ct));

        // Backoff doubles: 10 s after attempt 1, 20 s after attempt 2.
        foreach (var delay in new[] { TimeSpan.FromSeconds(10), TimeSpan.FromSeconds(20) })
        {
            clock.Advance(delay - TimeSpan.FromMilliseconds(1));
            Assert.Equal(0, await dispatcher.RunOnceAsync(ct));
            clock.Advance(TimeSpan.FromMilliseconds(1));
            Assert.Equal(1, await dispatcher.RunOnceAsync(ct));
        }

        var item = (await batch.GetAsync(b.BatchId, ct))!.Items[0];
        Assert.Equal((JobStatus.DeadLetter, 3), (item.Status, item.AttemptCount));
    }

}

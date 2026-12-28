using System.Reflection;
using Aml.Infra.Jobs;
using Aml.Services.Cases.CaseJobs;
using Aml.Services.Jobs;
using Aml.Services.Ports;
using Dapper;

namespace Aml.Tests.Architecture.Host;

[Architecture(typeof(JobDispatcher), typeof(JobStore))]
public sealed class JobRetryTests : ServiceTestBase
{
    private static readonly Dictionary<string, string> NoText = new() { ["a.txt"] = "" };

    [Fact]
    public async Task Concurrent_writes_commit_together_and_a_failing_write_is_undone_alone()
    {
        var ct = TestContext.Current.CancellationToken;
        var release = new TaskCompletionSource();
        var holding = _db.WriteAsync(async (c, tx) => { await release.Task; return 0; }, ct);
        var first = _db.WriteAsync((c, tx) => Task.FromResult(tx), ct);
        var writes = Enumerable.Range(0, 40).Select(i => _jobs.EnqueueAsync($"j{i}", "T", $"k{i}", "{}", T0, ct)).ToList();
        var failing = InsertThenFailAsync(ct);
        var duplicate = _jobs.EnqueueAsync("d1", "T", "k0", "{}", T0, ct);
        var last = _db.WriteAsync((c, tx) => Task.FromResult(tx), ct);
        release.SetResult();

        await holding;
        Assert.Same(await first, await last);
        Assert.All(await Task.WhenAll(writes), Assert.True);
        await Assert.ThrowsAsync<InvalidOperationException>(() => failing);
        Assert.False(await duplicate);
        var items = await _db.JobsAsync(ct);
        Assert.Equal(40, items.Count);
        Assert.DoesNotContain(items, j => j.JobId == new JobId("bad"));
    }

    private Task<int> InsertThenFailAsync(CancellationToken ct) => _db.WriteAsync<int>(async (c, tx) =>
    {
        await c.ExecuteAsync(new CommandDefinition(_db.Sql["Job.Enqueue"],
            new { jobId = "bad", jobType = "T", idempotencyKey = "bad", payload = "{}", caseId = (string?)null, now = T0.UtcDateTime.ToString("O") }, tx, cancellationToken: ct));
        throw new InvalidOperationException("fails after its insert");
    }, ct);

    [Fact]
    public async Task A_reader_that_throws_is_retried_as_an_exception_not_dead_lettered_as_invalid_input()
    {
        var ct = TestContext.Current.CancellationToken;
        var dispatcher = new JobDispatcher(_jobs, new BatchOptions { MaxAttempts = 2, RetryDelay = TimeSpan.Zero }, TimeProvider.System,
            TestCases.AnalysisJob(_db, _caseService, new FakeCaseInputFiles(_ => throw new NotSupportedException("reader bug"))));
        var caseId = await _cases.QueueCaseAsync("s1", "e1", NoText, ct);

        Assert.Equal(1, await dispatcher.RunOnceAsync(ct));
        var first = await _db.AnalysisJobAsync(caseId, ct);
        Assert.Equal((JobStatus.Pending, "EXCEPTION:NotSupportedException", 1), (first.Status, first.ErrorCode, first.AttemptCount));

        Assert.Equal(1, await dispatcher.RunOnceAsync(ct));
        var last = await _db.AnalysisJobAsync(caseId, ct);
        Assert.Equal((JobStatus.DeadLetter, "EXCEPTION:NotSupportedException", 2), (last.Status, last.ErrorCode, last.AttemptCount));
    }

    [Fact]
    public async Task Claimed_jobs_run_at_the_same_time_up_to_MaxWorkers()
    {
        var ct = TestContext.Current.CancellationToken;
        var store = DispatchProxy.Create<IJobStore, GatedFail>();
        var gate = (GatedFail)(object)store;
        gate.Inner = _jobs;
        var clock = new ManualTimeProvider(T0);
        var dispatcher = new JobDispatcher(store, new BatchOptions { MaxWorkers = 4 }, clock, TestCases.AnalysisJob(_db, _caseService, FakeCaseInputFiles.Unusable));
        for (var i = 1; i <= 4; i++) await _cases.QueueCaseAsync("s1", $"e{i}", NoText, ct, T0);

        var run = dispatcher.RunOnceAsync(ct);
        try
        {
            await gate.AllIn.Task.WaitAsync(TimeSpan.FromSeconds(30), ct);
        }
        finally
        {
            gate.Open.TrySetResult();
        }
        Assert.Equal(4, await run);
        Assert.All(await _db.JobsAsync(ct), j => Assert.Equal((JobStatus.DeadLetter, CaseAnalysisJob.InvalidInput), (j.Status, j.ErrorCode)));
    }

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
    public async Task A_failed_job_is_not_claimable_before_its_backoff_has_passed()
    {
        var ct = TestContext.Current.CancellationToken;
        var clock = new ManualTimeProvider(T0);
        var dispatcher = new JobDispatcher(_jobs, new BatchOptions { MaxAttempts = 3, RetryDelay = TimeSpan.FromSeconds(10) }, clock,
            TestCases.AnalysisJob(_db, _caseService, new FakeCaseInputFiles(_ => throw new TimeoutException("database unavailable"))));
        var caseId = await _cases.QueueCaseAsync("s1", "e1", NoText, ct, T0);
        Assert.Equal(1, await dispatcher.RunOnceAsync(ct));

        foreach (var delay in new[] { TimeSpan.FromSeconds(10), TimeSpan.FromSeconds(20) })
        {
            clock.Advance(delay - TimeSpan.FromMilliseconds(1));
            Assert.Equal(0, await dispatcher.RunOnceAsync(ct));
            clock.Advance(TimeSpan.FromMilliseconds(1));
            Assert.Equal(1, await dispatcher.RunOnceAsync(ct));
        }

        var item = await _db.AnalysisJobAsync(caseId, ct);
        Assert.Equal((JobStatus.DeadLetter, 3), (item.Status, item.AttemptCount));
    }
}

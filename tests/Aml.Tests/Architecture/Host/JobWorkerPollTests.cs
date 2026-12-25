using Aml.Hosting.Host;
using Aml.Services.Jobs;
using Aml.Services.Ports;
using Microsoft.Extensions.Logging.Abstractions;

namespace Aml.Tests.Architecture.Host;

/// <summary>An empty queue is polled every Batch:PollInterval, 2 s (pipeline-api-and-batch.md#controls), on the host's clock; a round that fails is counted.</summary>
[Architecture(typeof(JobWorker))]
public sealed class JobWorkerPollTests
{
    [Fact]
    public async Task A_round_that_starts_no_job_waits_PollInterval_on_the_host_s_clock_before_the_next()
    {
        var ct = TestContext.Current.CancellationToken;
        var clock = new ManualTimeProvider(new DateTimeOffset(2026, 12, 1, 0, 0, 0, TimeSpan.Zero));
        var queue = new EmptyQueue();
        var options = new BatchOptions();
        using var worker = new JobWorker(new JobDispatcher(queue, options, clock), options, clock, NullLogger<JobWorker>.Instance);

        await worker.StartAsync(ct);
        await Wait.UntilAsync(() => Task.FromResult(clock.TimersPending), n => n > 0, "the worker's poll", ct);
        clock.Advance(TimeSpan.FromSeconds(2) - TimeSpan.FromTicks(1));
        var beforeTheInterval = queue.Claims;
        clock.Advance(TimeSpan.FromTicks(1));
        await Wait.UntilAsync(() => Task.FromResult(queue.Claims), n => n >= 2, "the second round", ct);
        await worker.StopAsync(ct);

        Assert.Equal(1, beforeTheInterval);
    }

    // poc-delivery-plan.md#service: aml.job.rounds.failed counts each round that failed, and the worker tries the next.
    [Fact]
    public async Task Each_round_that_fails_is_counted_and_the_next_one_runs()
    {
        var ct = TestContext.Current.CancellationToken;
        var clock = new ManualTimeProvider(new DateTimeOffset(2026, 12, 1, 0, 0, 0, TimeSpan.Zero));
        var queue = new EmptyQueue { FailingClaims = 2 };
        var options = new BatchOptions();
        using var failed = new FlowMeasurements("aml.job.rounds.failed");
        using var worker = new JobWorker(new JobDispatcher(queue, options, clock), options, clock, NullLogger<JobWorker>.Instance);

        await worker.StartAsync(ct);
        for (var round = 1; round <= 2; round++)
        {
            await Wait.UntilAsync(() => Task.FromResult(clock.TimersPending), n => n > 0, "the worker's poll", ct);
            clock.Advance(options.PollInterval);
            await Wait.UntilAsync(() => Task.FromResult(queue.Claims), n => n > round, "the next round", ct);
        }
        await worker.StopAsync(ct);

        Assert.Equal([1L, 1L], failed.Seen.Select(m => m.Value));
    }

    private sealed class EmptyQueue : IJobStore
    {
        private int _claims;

        public int Claims => Volatile.Read(ref _claims);

        public int FailingClaims { get; init; }

        public Task<IReadOnlyList<ClaimedJob>> ClaimAsync(string leaseOwner, int take, DateTimeOffset now, DateTimeOffset leaseExpiry, CancellationToken ct) =>
            Interlocked.Increment(ref _claims) <= FailingClaims
                ? Task.FromException<IReadOnlyList<ClaimedJob>>(new InvalidOperationException("the job table cannot be read"))
                : Task.FromResult<IReadOnlyList<ClaimedJob>>([]);

        public Task<(int Reclaimed, int DeadLettered)> ReclaimExpiredAsync(int maxAttempts, DateTimeOffset now, DateTimeOffset retryAt, CancellationToken ct) =>
            Task.FromResult((0, 0));

        public Task<IReadOnlyList<JobId>> EnqueueAsync(IReadOnlyList<NewJob> jobs, DateTimeOffset now, CancellationToken ct) => throw new NotSupportedException();
        public Task<bool> RenewLeaseAsync(JobId jobId, string leaseOwner, DateTimeOffset leaseExpiry, CancellationToken ct) => throw new NotSupportedException();
        public Task<bool> CompleteAsync(JobId jobId, string leaseOwner, CaseId? caseId, int? revision, DateTimeOffset now, CancellationToken ct) =>
            throw new NotSupportedException();
        public Task<bool> FailAsync(JobId jobId, string leaseOwner, bool deadLetter, string errorCode, DateTimeOffset nextAttemptAt, DateTimeOffset now, CancellationToken ct) =>
            throw new NotSupportedException();
        public Task<bool> DeferAsync(JobId jobId, string leaseOwner, string errorCode, DateTimeOffset nextAttemptAt, CancellationToken ct) =>
            throw new NotSupportedException();
        public Task<JobStatus?> ReleaseAsync(JobId jobId, string leaseOwner, int maxReleases, int maxAttempts, DateTimeOffset now, CancellationToken ct) =>
            throw new NotSupportedException();
        public Task<IReadOnlyList<JobItem>> ListItemsAsync(BatchId batchId, CancellationToken ct, IReadOnlyCollection<JobStatus>? statuses = null,
            (DateTimeOffset At, string Id)? after = null, int limit = int.MaxValue) => throw new NotSupportedException();
        public Task<IReadOnlyDictionary<JobStatus, int>> CountsAsync(BatchId batchId, CancellationToken ct) => throw new NotSupportedException();
        public Task<(BatchId? BatchId, JobItem Item)?> GetByKeyAsync(IdempotencyKey idempotencyKey, CancellationToken ct) => throw new NotSupportedException();
        public Task<int> RerunAsync(BatchId batchId, DateTimeOffset now, CancellationToken ct) => throw new NotSupportedException();
    }
}

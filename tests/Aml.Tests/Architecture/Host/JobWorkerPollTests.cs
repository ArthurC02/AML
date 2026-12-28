using Aml.Hosting.Host;
using Aml.Services.Jobs;
using Aml.Services.Ports;
using Microsoft.Extensions.Logging.Abstractions;

namespace Aml.Tests.Architecture.Host;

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

        public Task<IReadOnlyList<ClaimedJob>> ClaimAsync(string leaseOwner, int take, LeaseTerm term, CancellationToken ct) =>
            Interlocked.Increment(ref _claims) <= FailingClaims
                ? Task.FromException<IReadOnlyList<ClaimedJob>>(new InvalidOperationException("the job table cannot be read"))
                : Task.FromResult<IReadOnlyList<ClaimedJob>>([]);

        public Task<(int Reclaimed, int DeadLettered)> ReclaimExpiredAsync(int maxAttempts, DateTimeOffset now, DateTimeOffset retryAt, CancellationToken ct) =>
            Task.FromResult((0, 0));

        public Task<IReadOnlyList<JobId>> EnqueueAsync(IReadOnlyList<NewJob> jobs, DateTimeOffset now, CancellationToken ct) => throw new NotSupportedException();
        public Task<bool> RenewLeaseAsync(JobLease lease, DateTimeOffset until, CancellationToken ct) => throw new NotSupportedException();
        public Task<bool> CompleteAsync(JobLease lease, JobResult result, DateTimeOffset now, CancellationToken ct) => throw new NotSupportedException();
        public Task<bool> FailAsync(JobLease lease, JobFailure failure, DateTimeOffset now, CancellationToken ct) => throw new NotSupportedException();
        public Task<bool> DeferAsync(JobLease lease, string errorCode, DateTimeOffset nextAttemptAt, CancellationToken ct) => throw new NotSupportedException();
        public Task<JobStatus?> ReleaseAsync(JobLease lease, JobLimits limits, DateTimeOffset now, CancellationToken ct) => throw new NotSupportedException();
        public Task<IReadOnlyList<JobItem>> ListItemsAsync(BatchId batchId, CancellationToken ct, IReadOnlyCollection<JobStatus>? statuses = null, PageAsked? page = null) =>
            throw new NotSupportedException();
        public Task<IReadOnlyDictionary<JobStatus, int>> CountsAsync(BatchId batchId, CancellationToken ct) => throw new NotSupportedException();
        public Task<(BatchId? BatchId, JobItem Item)?> GetByKeyAsync(IdempotencyKey idempotencyKey, CancellationToken ct) => throw new NotSupportedException();
        public Task<int> RerunAsync(BatchId batchId, DateTimeOffset now, CancellationToken ct) => throw new NotSupportedException();
    }
}

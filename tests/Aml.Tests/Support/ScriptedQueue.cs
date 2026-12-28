using Aml.Services.Ports;

namespace Aml.Tests;

internal sealed class ScriptedQueue(IJobStore inner, bool leaseLost = false, int completeFailures = 0, bool failThrows = false) : IJobStore
{
    private int _completeFailures = completeFailures;

    public Task<bool> RenewLeaseAsync(JobLease lease, DateTimeOffset until, CancellationToken ct) => leaseLost ? Task.FromResult(false) : inner.RenewLeaseAsync(lease, until, ct);
    public Task<IReadOnlyList<JobId>> EnqueueAsync(IReadOnlyList<NewJob> jobs, DateTimeOffset now, CancellationToken ct) => inner.EnqueueAsync(jobs, now, ct);
    public Task<IReadOnlyList<ClaimedJob>> ClaimAsync(string leaseOwner, int take, LeaseTerm term, CancellationToken ct) => inner.ClaimAsync(leaseOwner, take, term, ct);
    public Task<bool> CompleteAsync(JobLease lease, JobResult result, DateTimeOffset now, CancellationToken ct) =>
        Interlocked.Decrement(ref _completeFailures) >= 0 ? throw new IOException("disk") : inner.CompleteAsync(lease, result, now, ct);
    public Task<bool> FailAsync(JobLease lease, JobFailure failure, DateTimeOffset now, CancellationToken ct) =>
        failThrows ? throw new IOException("disk") : inner.FailAsync(lease, failure, now, ct);
    public Task<bool> DeferAsync(JobLease lease, string errorCode, DateTimeOffset nextAttemptAt, CancellationToken ct) => inner.DeferAsync(lease, errorCode, nextAttemptAt, ct);
    public Task<JobStatus?> ReleaseAsync(JobLease lease, JobLimits limits, DateTimeOffset now, CancellationToken ct) => inner.ReleaseAsync(lease, limits, now, ct);
    public Task<(int Reclaimed, int DeadLettered)> ReclaimExpiredAsync(int maxAttempts, DateTimeOffset now, DateTimeOffset retryAt, CancellationToken ct) => inner.ReclaimExpiredAsync(maxAttempts, now, retryAt, ct);
    public Task<IReadOnlyList<JobItem>> ListItemsAsync(BatchId batchId, CancellationToken ct, IReadOnlyCollection<JobStatus>? statuses = null, PageAsked? page = null) =>
        inner.ListItemsAsync(batchId, ct, statuses, page);
    public Task<IReadOnlyDictionary<JobStatus, int>> CountsAsync(BatchId batchId, CancellationToken ct) => inner.CountsAsync(batchId, ct);
    public Task<int> RerunAsync(BatchId batchId, DateTimeOffset now, CancellationToken ct) => inner.RerunAsync(batchId, now, ct);
    public Task<(BatchId? BatchId, JobItem Item)?> GetByKeyAsync(IdempotencyKey idempotencyKey, CancellationToken ct) => inner.GetByKeyAsync(idempotencyKey, ct);
}

using Aml.Services.Ports;

namespace Aml.Tests;

internal sealed class ScriptedQueue(IJobStore inner, bool leaseLost = false, int completeFailures = 0) : IJobStore
{
    private int _completeFailures = completeFailures;
    private Func<Task>? _beforeComplete;

    public void BeforeComplete(Func<Task> once) => _beforeComplete = once;

    public Task<bool> RenewLeaseAsync(JobLease lease, DateTimeOffset until, CancellationToken ct) => leaseLost ? Task.FromResult(false) : inner.RenewLeaseAsync(lease, until, ct);
    public Task<IReadOnlyList<JobId>> EnqueueAsync(IReadOnlyList<NewJob> jobs, DateTimeOffset now, CancellationToken ct) => inner.EnqueueAsync(jobs, now, ct);
    public Task<IReadOnlyList<ClaimedJob>> ClaimAsync(string leaseOwner, int take, LeaseTerm term, CancellationToken ct) => inner.ClaimAsync(leaseOwner, take, term, ct);
    public async Task<bool> CompleteAsync(JobLease lease, JobResult result, DateTimeOffset now, CancellationToken ct)
    {
        if (Interlocked.Exchange(ref _beforeComplete, null) is { } once) await once();
        return Interlocked.Decrement(ref _completeFailures) >= 0 ? throw new IOException("disk") : await inner.CompleteAsync(lease, result, now, ct);
    }

    public Task<bool> FailAsync(JobLease lease, JobFailure failure, DateTimeOffset now, CancellationToken ct) => inner.FailAsync(lease, failure, now, ct);
    public Task<bool> DeferAsync(JobLease lease, string errorCode, DateTimeOffset nextAttemptAt, CancellationToken ct) => inner.DeferAsync(lease, errorCode, nextAttemptAt, ct);
    public Task<JobStatus?> ReleaseAsync(JobLease lease, JobLimits limits, DateTimeOffset now, CancellationToken ct) => inner.ReleaseAsync(lease, limits, now, ct);
    public Task<(int Reclaimed, int DeadLettered)> ReclaimExpiredAsync(int maxAttempts, DateTimeOffset now, DateTimeOffset retryAt, CancellationToken ct) => inner.ReclaimExpiredAsync(maxAttempts, now, retryAt, ct);
    public Task<IReadOnlyList<JobItem>> ListItemsAsync(BatchId batchId, IReadOnlyCollection<JobStatus> statuses, PageAsked page, CancellationToken ct) =>
        inner.ListItemsAsync(batchId, statuses, page, ct);
    public Task<IReadOnlyDictionary<JobStatus, int>> CountsAsync(BatchId batchId, CancellationToken ct) => inner.CountsAsync(batchId, ct);
    public Task<int> RerunAsync(BatchId batchId, DateTimeOffset now, CancellationToken ct) => inner.RerunAsync(batchId, now, ct);
    public Task<(BatchId? BatchId, JobItem Item)?> GetByKeyAsync(IdempotencyKey idempotencyKey, CancellationToken ct) => inner.GetByKeyAsync(idempotencyKey, ct);
}

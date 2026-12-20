using Aml.Services.Ports;

namespace Aml.Tests;

/// <summary>The job table as a worker may meet it: its lease passed to another worker (renewing fails), or a write failing;
/// the completion write fails the first <paramref name="completeFailures"/> times.</summary>
internal sealed class ScriptedQueue(IJobStore inner, bool leaseLost = false, int completeFailures = 0, bool failThrows = false) : IJobStore
{
    private int _completeFailures = completeFailures;

    public Task<bool> RenewLeaseAsync(JobId jobId, string leaseOwner, DateTimeOffset leaseExpiry, CancellationToken ct) =>
        leaseLost ? Task.FromResult(false) : inner.RenewLeaseAsync(jobId, leaseOwner, leaseExpiry, ct);
    public Task<IReadOnlyList<JobId>> EnqueueAsync(IReadOnlyList<NewJob> jobs, DateTimeOffset now, CancellationToken ct) => inner.EnqueueAsync(jobs, now, ct);
    public Task<IReadOnlyList<ClaimedJob>> ClaimAsync(string leaseOwner, int take, DateTimeOffset now, DateTimeOffset leaseExpiry, CancellationToken ct) =>
        inner.ClaimAsync(leaseOwner, take, now, leaseExpiry, ct);
    public Task<bool> CompleteAsync(JobId jobId, string leaseOwner, CaseId? caseId, int? revision, DateTimeOffset now, CancellationToken ct) =>
        Interlocked.Decrement(ref _completeFailures) >= 0 ? throw new IOException("disk") : inner.CompleteAsync(jobId, leaseOwner, caseId, revision, now, ct);
    public Task<bool> FailAsync(JobId jobId, string leaseOwner, bool deadLetter, string errorCode, DateTimeOffset nextAttemptAt, DateTimeOffset now, CancellationToken ct) =>
        failThrows ? throw new IOException("disk") : inner.FailAsync(jobId, leaseOwner, deadLetter, errorCode, nextAttemptAt, now, ct);
    public Task<bool> DeferAsync(JobId jobId, string leaseOwner, string errorCode, DateTimeOffset nextAttemptAt, CancellationToken ct) =>
        inner.DeferAsync(jobId, leaseOwner, errorCode, nextAttemptAt, ct);
    public Task<JobStatus?> ReleaseAsync(JobId jobId, string leaseOwner, int maxReleases, int maxAttempts, DateTimeOffset now, CancellationToken ct) => inner.ReleaseAsync(jobId, leaseOwner, maxReleases, maxAttempts, now, ct);
    public Task<(int Reclaimed, int DeadLettered)> ReclaimExpiredAsync(int maxAttempts, DateTimeOffset now, DateTimeOffset retryAt, CancellationToken ct) => inner.ReclaimExpiredAsync(maxAttempts, now, retryAt, ct);
    public Task<IReadOnlyList<JobItem>> ListItemsAsync(BatchId batchId, CancellationToken ct,
        IReadOnlyCollection<JobStatus>? statuses = null, (DateTimeOffset At, string Id)? after = null, int limit = int.MaxValue) =>
        inner.ListItemsAsync(batchId, ct, statuses, after, limit);
    public Task<IReadOnlyDictionary<JobStatus, int>> CountsAsync(BatchId batchId, CancellationToken ct) => inner.CountsAsync(batchId, ct);
    public Task<int> RerunAsync(BatchId batchId, DateTimeOffset now, CancellationToken ct) => inner.RerunAsync(batchId, now, ct);
    public Task<(BatchId? BatchId, JobItem Item)?> GetByKeyAsync(IdempotencyKey idempotencyKey, CancellationToken ct) => inner.GetByKeyAsync(idempotencyKey, ct);
}

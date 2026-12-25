using Aml.Core.SharedKernel.Ids;

namespace Aml.Services.Ports;

public enum JobStatus { Pending, Running, Succeeded, DeadLetter }

public sealed record ClaimedJob(JobId JobId, string JobType, int AttemptCount, string Payload, string LeaseOwner, DateTimeOffset DueAt);

public sealed record NewJob(JobId JobId, string JobType, BatchId BatchId, IdempotencyKey IdempotencyKey, string Payload, CaseId? CaseId = null);

public sealed record JobItem(JobId JobId, IdempotencyKey? IdempotencyKey, JobStatus Status, int AttemptCount,
    CaseId? CaseId, int? AnalysisRevision, string? ErrorCode, DateTimeOffset? CompletedAt, DateTimeOffset CreatedAt);

public interface IJobStore
{
    Task<IReadOnlyList<JobId>> EnqueueAsync(IReadOnlyList<NewJob> jobs, DateTimeOffset now, CancellationToken ct);

    Task<IReadOnlyList<ClaimedJob>> ClaimAsync(string leaseOwner, int take, DateTimeOffset now, DateTimeOffset leaseExpiry, CancellationToken ct);

    Task<bool> RenewLeaseAsync(JobId jobId, string leaseOwner, DateTimeOffset leaseExpiry, CancellationToken ct);

    Task<bool> CompleteAsync(JobId jobId, string leaseOwner, CaseId? caseId, int? revision, DateTimeOffset now, CancellationToken ct);

    Task<bool> FailAsync(JobId jobId, string leaseOwner, bool deadLetter, string errorCode, DateTimeOffset nextAttemptAt, DateTimeOffset now, CancellationToken ct);

    Task<bool> DeferAsync(JobId jobId, string leaseOwner, string errorCode, DateTimeOffset nextAttemptAt, CancellationToken ct);

    Task<JobStatus?> ReleaseAsync(JobId jobId, string leaseOwner, int maxReleases, int maxAttempts, DateTimeOffset now, CancellationToken ct);

    Task<(int Reclaimed, int DeadLettered)> ReclaimExpiredAsync(int maxAttempts, DateTimeOffset now, DateTimeOffset retryAt, CancellationToken ct);

    Task<IReadOnlyList<JobItem>> ListItemsAsync(BatchId batchId, CancellationToken ct,
        IReadOnlyCollection<JobStatus>? statuses = null, (DateTimeOffset At, string Id)? after = null, int limit = int.MaxValue);

    Task<IReadOnlyDictionary<JobStatus, int>> CountsAsync(BatchId batchId, CancellationToken ct);

    Task<(BatchId? BatchId, JobItem Item)?> GetByKeyAsync(IdempotencyKey idempotencyKey, CancellationToken ct);

    Task<int> RerunAsync(BatchId batchId, DateTimeOffset now, CancellationToken ct);
}

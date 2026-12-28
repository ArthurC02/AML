using Aml.Core.SharedKernel.Ids;

namespace Aml.Services.Ports;

public enum JobStatus { Pending, Running, Succeeded, DeadLetter }

public sealed record JobLease(JobId JobId, string Owner);

public sealed record LeaseTerm(DateTimeOffset From, DateTimeOffset Until);

public sealed record ClaimedJob(JobLease Lease, string JobType, int AttemptCount, string Payload, DateTimeOffset DueAt)
{
    public JobId JobId => Lease.JobId;
}

public sealed record JobResult(CaseId? CaseId, int? Revision);

public sealed record JobFailure(string ErrorCode, bool DeadLetter, DateTimeOffset NextAttemptAt);

public sealed record JobLimits(int MaxReleases, int MaxAttempts);

public sealed record NewJob(JobId JobId, string JobType, BatchId BatchId, IdempotencyKey IdempotencyKey, string Payload, CaseId? CaseId = null);

public sealed record JobItem(JobId JobId, IdempotencyKey? IdempotencyKey, JobStatus Status, int AttemptCount,
    CaseId? CaseId, int? AnalysisRevision, string? ErrorCode, DateTimeOffset? CompletedAt, DateTimeOffset CreatedAt);

public sealed record PageAsked(int Size, (DateTimeOffset At, string Id)? After = null)
{
    public static readonly PageAsked Every = new(int.MaxValue - 1);
}

public interface IJobStore
{
    Task<IReadOnlyList<JobId>> EnqueueAsync(IReadOnlyList<NewJob> jobs, DateTimeOffset now, CancellationToken ct);

    Task<IReadOnlyList<ClaimedJob>> ClaimAsync(string leaseOwner, int take, LeaseTerm term, CancellationToken ct);

    Task<bool> RenewLeaseAsync(JobLease lease, DateTimeOffset until, CancellationToken ct);

    Task<bool> CompleteAsync(JobLease lease, JobResult result, DateTimeOffset now, CancellationToken ct);

    Task<bool> FailAsync(JobLease lease, JobFailure failure, DateTimeOffset now, CancellationToken ct);

    Task<bool> DeferAsync(JobLease lease, string errorCode, DateTimeOffset nextAttemptAt, CancellationToken ct);

    Task<JobStatus?> ReleaseAsync(JobLease lease, JobLimits limits, DateTimeOffset now, CancellationToken ct);

    Task<(int Reclaimed, int DeadLettered)> ReclaimExpiredAsync(int maxAttempts, DateTimeOffset now, DateTimeOffset retryAt, CancellationToken ct);

    Task<IReadOnlyList<JobItem>> ListItemsAsync(BatchId batchId, CancellationToken ct, IReadOnlyCollection<JobStatus>? statuses = null, PageAsked? page = null);

    Task<IReadOnlyDictionary<JobStatus, int>> CountsAsync(BatchId batchId, CancellationToken ct);

    Task<(BatchId? BatchId, JobItem Item)?> GetByKeyAsync(IdempotencyKey idempotencyKey, CancellationToken ct);

    Task<int> RerunAsync(BatchId batchId, DateTimeOffset now, CancellationToken ct);
}

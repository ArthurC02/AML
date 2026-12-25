using Aml.Core.SharedKernel.Ids;

namespace Aml.Services.Ports;

public enum JobStatus { Pending, Running, Succeeded, DeadLetter }

/// <summary><paramref name="LeaseOwner"/>: every later change of the job must give it.</summary>
public sealed record ClaimedJob(JobId JobId, string JobType, int AttemptCount, string Payload, string LeaseOwner, DateTimeOffset DueAt);

/// <summary><paramref name="CaseId"/>: set from the start only by a job that works on one Case (PIN_CASE_PAGES).</summary>
public sealed record NewJob(JobId JobId, string JobType, BatchId BatchId, IdempotencyKey IdempotencyKey, string Payload, CaseId? CaseId = null);

public sealed record JobItem(JobId JobId, IdempotencyKey? IdempotencyKey, JobStatus Status, int AttemptCount,
    CaseId? CaseId, int? AnalysisRevision, string? ErrorCode, DateTimeOffset? CompletedAt, DateTimeOffset CreatedAt);

/// <summary>Durable job table (decisions.md#application-persistence-and-batch). Every change after the claim requires the
/// caller to own the lease; a new owner per claim shuts out an earlier attempt. A change that dead-letters a FETCH_PAGE,
/// SEARCH_WEB or LOOK_UP_JUDGMENTS job stores its page or run FAILED in the same transaction.</summary>
public interface IJobStore
{
    /// <summary>One transaction; the ids queued, skipping keys already queued (a dead-lettered ANALYZE_CASE gives its key up).</summary>
    Task<IReadOnlyList<JobId>> EnqueueAsync(IReadOnlyList<NewJob> jobs, DateTimeOffset now, CancellationToken ct);

    Task<IReadOnlyList<ClaimedJob>> ClaimAsync(string leaseOwner, int take, DateTimeOffset now, DateTimeOffset leaseExpiry, CancellationToken ct);

    /// <summary>False when the caller no longer owns the lease (here and below: nothing changed).</summary>
    Task<bool> RenewLeaseAsync(JobId jobId, string leaseOwner, DateTimeOffset leaseExpiry, CancellationToken ct);

    Task<bool> CompleteAsync(JobId jobId, string leaseOwner, CaseId? caseId, int? revision, DateTimeOffset now, CancellationToken ct);

    Task<bool> FailAsync(JobId jobId, string leaseOwner, bool deadLetter, string errorCode, DateTimeOffset nextAttemptAt, DateTimeOffset now, CancellationToken ct);

    /// <summary>With the attempt given back: overtaken, not failed, so it never dead-letters from here.</summary>
    Task<bool> DeferAsync(JobId jobId, string leaseOwner, string errorCode, DateTimeOffset nextAttemptAt, CancellationToken ct);

    /// <summary>The attempt given back for the first <paramref name="maxReleases"/>; past them, DEAD_LETTER (RELEASE_LIMIT)
    /// once the attempts are spent. Null when the caller no longer owns the lease.</summary>
    Task<JobStatus?> ReleaseAsync(JobId jobId, string leaseOwner, int maxReleases, int maxAttempts, DateTimeOffset now, CancellationToken ct);

    /// <summary>LEASE_EXPIRED either way.</summary>
    Task<(int Reclaimed, int DeadLettered)> ReclaimExpiredAsync(int maxAttempts, DateTimeOffset now, DateTimeOffset retryAt, CancellationToken ct);

    /// <summary>Null statuses means all; ordered by (created at, id).</summary>
    Task<IReadOnlyList<JobItem>> ListItemsAsync(BatchId batchId, CancellationToken ct,
        IReadOnlyCollection<JobStatus>? statuses = null, (DateTimeOffset At, string Id)? after = null, int limit = int.MaxValue);

    Task<IReadOnlyDictionary<JobStatus, int>> CountsAsync(BatchId batchId, CancellationToken ct);

    Task<(BatchId? BatchId, JobItem Item)?> GetByKeyAsync(IdempotencyKey idempotencyKey, CancellationToken ct);

    /// <summary>Gives the batch's dead-lettered items a fresh retry budget, except one submitted again since.</summary>
    Task<int> RerunAsync(BatchId batchId, DateTimeOffset now, CancellationToken ct);
}

namespace Aml.Services.Ports;

public enum JobStatus { Pending, Running, Succeeded, DeadLetter }

/// <summary><paramref name="LeaseOwner"/>: every later change of the job must give it.</summary>
public sealed record ClaimedJob(string JobId, string JobType, int AttemptCount, string Payload, string LeaseOwner);

/// <summary><paramref name="CaseId"/>: set from the start only by a job that works on one Case (PIN_CASE_PAGES).</summary>
public sealed record NewJob(string JobId, string JobType, string BatchId, string IdempotencyKey, string Payload, string? CaseId = null);

public sealed record JobItem(string JobId, string IdempotencyKey, JobStatus Status, int AttemptCount,
    string? CaseId, int? AnalysisRevision, string? ErrorCode, DateTimeOffset? CompletedAt, DateTimeOffset CreatedAt);

/// <summary>Durable job table (decisions.md#application-persistence-and-batch). Every change after the claim requires the
/// caller to own the lease; a new owner per claim shuts out an earlier attempt. A change that dead-letters a FETCH_PAGE or
/// SEARCH_WEB job stores its page or search run FAILED in the same transaction.</summary>
public interface IJobStore
{
    /// <summary>One transaction; returns the ids queued, skipping keys already queued.</summary>
    Task<IReadOnlyList<string>> EnqueueAsync(IReadOnlyList<NewJob> jobs, DateTimeOffset now, CancellationToken ct);

    Task<IReadOnlyList<ClaimedJob>> ClaimAsync(string leaseOwner, int take, DateTimeOffset now, DateTimeOffset leaseExpiry, CancellationToken ct);

    /// <summary>False when the caller no longer owns the lease (here and below: nothing changed).</summary>
    Task<bool> RenewLeaseAsync(string jobId, string leaseOwner, DateTimeOffset leaseExpiry, CancellationToken ct);

    Task<bool> CompleteAsync(string jobId, string leaseOwner, string? caseId, int? revision, DateTimeOffset now, CancellationToken ct);

    Task<bool> FailAsync(string jobId, string leaseOwner, bool deadLetter, string errorCode, DateTimeOffset nextAttemptAt, DateTimeOffset now, CancellationToken ct);

    /// <summary>With the attempt given back: overtaken, not failed, so it never dead-letters from here.</summary>
    Task<bool> DeferAsync(string jobId, string leaseOwner, string errorCode, DateTimeOffset nextAttemptAt, CancellationToken ct);

    /// <summary>The attempt given back for the first <paramref name="maxReleases"/>; past them, DEAD_LETTER (RELEASE_LIMIT)
    /// once the attempts are spent. Null when the caller no longer owns the lease.</summary>
    Task<JobStatus?> ReleaseAsync(string jobId, string leaseOwner, int maxReleases, int maxAttempts, DateTimeOffset now, CancellationToken ct);

    /// <summary>LEASE_EXPIRED either way.</summary>
    Task<(int Reclaimed, int DeadLettered)> ReclaimExpiredAsync(int maxAttempts, DateTimeOffset now, DateTimeOffset retryAt, CancellationToken ct);

    /// <summary>Null statuses means all; ordered by (created at, id).</summary>
    Task<IReadOnlyList<JobItem>> ListItemsAsync(string batchId, CancellationToken ct,
        IReadOnlyCollection<JobStatus>? statuses = null, (DateTimeOffset At, string Id)? after = null, int limit = int.MaxValue);

    Task<IReadOnlyDictionary<JobStatus, int>> CountsAsync(string batchId, CancellationToken ct);

    Task<(string BatchId, JobItem Item)?> GetByKeyAsync(string idempotencyKey, CancellationToken ct);

    /// <summary>Gives the batch's dead-lettered items a fresh retry budget.</summary>
    Task<int> RerunAsync(string batchId, DateTimeOffset now, CancellationToken ct);
}

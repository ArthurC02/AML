namespace Aml.Services.Ports;

public enum JobStatus { Pending, Running, Succeeded, DeadLetter }

/// <summary>A job claimed under <paramref name="LeaseOwner"/>, the owner every later change of the job must give.</summary>
public sealed record ClaimedJob(string JobId, string JobType, int AttemptCount, string Payload, string LeaseOwner);

/// <summary>A job to queue; the idempotency key is unique across the job table. <paramref name="CaseId"/>: the Case a job works
/// on from its start (PIN_CASE_PAGES); others take theirs when they complete.</summary>
public sealed record NewJob(string JobId, string JobType, string BatchId, string IdempotencyKey, string Payload, string? CaseId = null);

public sealed record JobItem(string JobId, string IdempotencyKey, JobStatus Status, int AttemptCount,
    string? CaseId, int? AnalysisRevision, string? ErrorCode, DateTimeOffset? CompletedAt, DateTimeOffset CreatedAt);

/// <summary>
/// Durable job table (docs/decisions.md#application-persistence-and-batch). Every state change after the claim requires the caller to own the lease of a RUNNING job. A
/// caller gives a new lease owner to every claim, so a lease that expired and was claimed again, even by the same process, shuts
/// out the earlier attempt. Every change that dead-letters a FETCH_PAGE job (FailAsync, ReleaseAsync, ReclaimExpiredAsync) stores,
/// in the same transaction, the page still PENDING under it FAILED with the job's error code (external-sources.md#received-url-source-2).
/// </summary>
public interface IJobStore
{
    /// <summary>Queues every job in one transaction; returns the ids of those queued, skipping keys already queued.</summary>
    Task<IReadOnlyList<string>> EnqueueAsync(IReadOnlyList<NewJob> jobs, DateTimeOffset now, CancellationToken ct);

    /// <summary>Claims up to <paramref name="take"/> due jobs; each one is owned exclusively until the lease expires.</summary>
    Task<IReadOnlyList<ClaimedJob>> ClaimAsync(string leaseOwner, int take, DateTimeOffset now, DateTimeOffset leaseExpiry, CancellationToken ct);

    /// <summary>Extends the lease of a running job. False when the caller no longer owns it.</summary>
    Task<bool> RenewLeaseAsync(string jobId, string leaseOwner, DateTimeOffset leaseExpiry, CancellationToken ct);

    /// <summary>False when the caller no longer owns the lease (nothing changed). A job that writes no Case (FETCH_PAGE) passes nulls.</summary>
    Task<bool> CompleteAsync(string jobId, string leaseOwner, string? caseId, int? revision, DateTimeOffset now, CancellationToken ct);

    /// <summary>Back to PENDING at <paramref name="nextAttemptAt"/>, or DEAD_LETTER. False when the caller no longer owns the lease.</summary>
    Task<bool> FailAsync(string jobId, string leaseOwner, bool deadLetter, string errorCode, DateTimeOffset nextAttemptAt, DateTimeOffset now, CancellationToken ct);

    /// <summary>
    /// Back to PENDING at <paramref name="nextAttemptAt"/> with the attempt given back: the job's work was overtaken by newer
    /// state, not failed, so it never dead-letters from here. False when the caller no longer owns the lease.
    /// </summary>
    Task<bool> DeferAsync(string jobId, string leaseOwner, string errorCode, DateTimeOffset nextAttemptAt, CancellationToken ct);

    /// <summary>
    /// Back to PENDING now (host stopping), giving the interrupted attempt back for the first <paramref name="maxReleases"/>
    /// releases of the job; past them, DEAD_LETTER (RELEASE_LIMIT) once <paramref name="maxAttempts"/> are spent. Returns the
    /// job's new status (Pending or DeadLetter); null when the caller no longer owns the lease.
    /// </summary>
    Task<JobStatus?> ReleaseAsync(string jobId, string leaseOwner, int maxReleases, int maxAttempts, DateTimeOffset now, CancellationToken ct);

    /// <summary>
    /// Returns RUNNING jobs with an expired lease to the queue, due at <paramref name="retryAt"/>, or dead-letters them when
    /// the retry budget is spent (LEASE_EXPIRED either way). Returns how many went back to the queue and how many were dead-lettered.
    /// </summary>
    Task<(int Reclaimed, int DeadLettered)> ReclaimExpiredAsync(int maxAttempts, DateTimeOffset now, DateTimeOffset retryAt, CancellationToken ct);

    /// <summary>Null statuses means all; ordered by (created at, id), starting after <paramref name="after"/>.</summary>
    Task<IReadOnlyList<JobItem>> ListItemsAsync(string batchId, CancellationToken ct,
        IReadOnlyCollection<JobStatus>? statuses = null, (DateTimeOffset At, string Id)? after = null, int limit = int.MaxValue);

    /// <summary>Empty for an unknown batch.</summary>
    Task<IReadOnlyDictionary<JobStatus, int>> CountsAsync(string batchId, CancellationToken ct);

    /// <summary>The job queued under <paramref name="idempotencyKey"/> and the batch it is queued under, or null.</summary>
    Task<(string BatchId, JobItem Item)?> GetByKeyAsync(string idempotencyKey, CancellationToken ct);

    /// <summary>Gives the batch's dead-lettered items a fresh retry budget.</summary>
    Task<int> RerunAsync(string batchId, DateTimeOffset now, CancellationToken ct);
}

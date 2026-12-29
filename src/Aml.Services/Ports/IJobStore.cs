using System.Text.Json;
using Aml.Contracts.Json;
using Aml.Core.SharedKernel.Ids;

namespace Aml.Services.Ports;

public enum JobStatus { Pending, Running, Succeeded, DeadLetter }

public sealed record JobLease(JobId JobId, string Owner);

public sealed record LeaseTerm(DateTimeOffset From, DateTimeOffset Until);

public sealed record ClaimedJob(JobLease Lease, string JobType, int AttemptCount, string Payload, DateTimeOffset DueAt)
{
    public JobId JobId => Lease.JobId;
}

public sealed record JobFailure(string ErrorCode, bool DeadLetter, DateTimeOffset NextAttemptAt);

public sealed record JobLimits(int MaxReleases, int MaxAttempts);

public sealed record NewJob(JobId JobId, string JobType, IdempotencyKey IdempotencyKey, string Payload, CaseId? CaseId = null)
{
    public static NewJob Of<T>(string jobType, T payload, string? about = null)
    {
        var jobId = new JobId(Guid.CreateVersion7().ToString());
        return new(jobId, jobType, new IdempotencyKey($"{jobType}:{about ?? jobId.ToString()}"), JsonSerializer.Serialize(payload, AmlJson.Options));
    }
}

public sealed record PageAsked(int Size, (DateTimeOffset At, string Id)? After = null);

public interface IJobStore
{
    Task<bool> EnqueueAsync(NewJob job, DateTimeOffset now, CancellationToken ct);

    Task<bool> ResumeAsync(NewJob analysis, DateTimeOffset now, CancellationToken ct);

    Task<IReadOnlyList<ClaimedJob>> ClaimAsync(string leaseOwner, int take, LeaseTerm term, CancellationToken ct);

    Task<bool> RenewLeaseAsync(JobLease lease, DateTimeOffset until, CancellationToken ct);

    Task<bool> CompleteAsync(JobLease lease, int? revision, DateTimeOffset now, CancellationToken ct);

    Task<bool> FailAsync(JobLease lease, JobFailure failure, DateTimeOffset now, CancellationToken ct);

    Task<bool> DeferAsync(JobLease lease, string errorCode, DateTimeOffset nextAttemptAt, CancellationToken ct);

    Task<JobStatus?> ReleaseAsync(JobLease lease, JobLimits limits, DateTimeOffset now, CancellationToken ct);

    Task<(int Reclaimed, int DeadLettered)> ReclaimExpiredAsync(int maxAttempts, DateTimeOffset now, DateTimeOffset retryAt, CancellationToken ct);
}

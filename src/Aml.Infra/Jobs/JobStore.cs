using Aml.Core.SharedKernel.Ids;
using Aml.Infra.Persistence;
using Aml.Services.Ports;
using Dapper;
using Microsoft.Data.Sqlite;
using static Aml.Core.SharedKernel.EnumCodes;
using static Aml.Infra.Persistence.SqliteValues;

namespace Aml.Infra.Jobs;

internal sealed class JobQueue(SqliteDatabase db)
{
    public async Task<bool> TryEnqueueAsync(SqliteTransaction tx, NewJob job, string now, CancellationToken ct)
    {
        try
        {
            await tx.Connection!.ExecuteAsync(new CommandDefinition(db.Sql["Job.Enqueue"], new
            {
                jobId = job.JobId.ToString(),
                jobType = job.JobType,
                idempotencyKey = job.IdempotencyKey.ToString(),
                payload = job.Payload,
                caseId = job.CaseId?.ToString(),
                now,
            }, tx, cancellationToken: ct)).ConfigureAwait(false);
            return true;
        }
        catch (SqliteException e) when (SqliteDatabase.IsDuplicate(e))
        {
            return false;
        }
    }

    public async Task CompleteAsync(SqliteTransaction tx, JobLease lease, (int Revision, DateTimeOffset At) written, CancellationToken ct)
    {
        var ended = await tx.Connection!.QueryAsync(new CommandDefinition(db.Sql["Job.Complete"], Completed(lease, written.Revision, written.At), tx, cancellationToken: ct)).ConfigureAwait(false);
        if (!ended.Any()) throw new InvalidOperationException($"Job {lease.JobId} lost its lease; revision {written.Revision} was not written.");
    }

    public static object Completed(JobLease lease, int? revision, DateTimeOffset at) => new { jobId = lease.JobId.ToString(), leaseOwner = lease.Owner, revision, now = FormatTime(at) };
}

public sealed class JobStore(SqliteDatabase db, IEnumerable<IJobOwner> owners) : IJobStore
{
    private readonly IReadOnlyList<IJobOwner> _owners = [.. owners];
    private readonly JobQueue _queue = new(db);

    private sealed record ClaimedRow(string JobId, string JobType, long AttemptCount, string Payload, string NextAttemptAt);

    private sealed record LeftRow(string Status, string? CaseId)
    {
        public bool HasEnded => Status is "SUCCEEDED" || IsDead;

        public bool IsDead => Status is "DEAD_LETTER";
    }

    public Task<bool> EnqueueAsync(NewJob job, DateTimeOffset now, CancellationToken ct) =>
        db.WriteAsync(async (c, tx) =>
        {
            var at = FormatTime(now);
            await c.ExecuteAsync(new CommandDefinition(db.Sql["Job.SupersedeAnalyses"], new { caseId = job.CaseId?.ToString(), now = at }, tx, cancellationToken: ct)).ConfigureAwait(false);
            return await _queue.TryEnqueueAsync(tx, job, at, ct).ConfigureAwait(false);
        }, ct);

    public Task<bool> ResumeAsync(NewJob analysis, DateTimeOffset now, CancellationToken ct) =>
        db.WriteAsync(async (c, tx) =>
        {
            var args = new { caseId = analysis.CaseId!.ToString(), now = FormatTime(now) };
            if (await c.ExecuteScalarAsync<long>(new CommandDefinition(db.Sql["Job.CountOpenOfCase"], args, tx, cancellationToken: ct)).ConfigureAwait(false) > 0) return false;
            return await c.ExecuteAsync(new CommandDefinition(db.Sql["Job.RerunAnalysis"], args, tx, cancellationToken: ct)).ConfigureAwait(false) > 0
                || await _queue.TryEnqueueAsync(tx, analysis, args.now, ct).ConfigureAwait(false);
        }, ct);

    public Task<IReadOnlyList<ClaimedJob>> ClaimAsync(string leaseOwner, int take, LeaseTerm term, CancellationToken ct) =>
        db.WriteAsync<IReadOnlyList<ClaimedJob>>(async (c, tx) =>
        {
            var ids = await c.QueryAsync<string>(new CommandDefinition(db.Sql["Job.ListClaimable"], new { now = FormatTime(term.From), take }, tx, cancellationToken: ct)).ConfigureAwait(false);
            var claimed = new List<ClaimedJob?>();
            foreach (var jobId in ids) claimed.Add(await TryClaimAsync(tx, new JobLease(new JobId(jobId), leaseOwner), term.Until, ct).ConfigureAwait(false));
            return [.. claimed.OfType<ClaimedJob>()];
        }, ct);

    private async Task<ClaimedJob?> TryClaimAsync(SqliteTransaction tx, JobLease lease, DateTimeOffset until, CancellationToken ct)
    {
        var c = tx.Connection!;
        var jobId = lease.JobId.ToString();
        var won = await c.ExecuteAsync(new CommandDefinition(db.Sql["Job.Claim"],
            new { jobId, leaseOwner = lease.Owner, leaseExpiry = FormatTime(until) }, tx, cancellationToken: ct)).ConfigureAwait(false);
        if (won != 1) return null;
        var row = await c.QuerySingleAsync<ClaimedRow>(new CommandDefinition(db.Sql["Job.GetClaimed"], new { jobId }, tx, cancellationToken: ct)).ConfigureAwait(false);
        return new ClaimedJob(lease, row.JobType, (int)row.AttemptCount, row.Payload, ParseTime(row.NextAttemptAt));
    }

    public Task<bool> RenewLeaseAsync(JobLease lease, DateTimeOffset until, CancellationToken ct) =>
        ChangesOneAsync("Job.RenewLease", new { jobId = lease.JobId.ToString(), leaseOwner = lease.Owner, leaseExpiry = FormatTime(until) }, ct);

    public async Task<bool> CompleteAsync(JobLease lease, int? revision, DateTimeOffset now, CancellationToken ct) =>
        (await LeaveAsync("Job.Complete", JobQueue.Completed(lease, revision, now), ct).ConfigureAwait(false)).Count == 1;

    public async Task<JobStatus?> ReleaseAsync(JobLease lease, JobLimits limits, DateTimeOffset now, CancellationToken ct) =>
        (await LeaveAsync("Job.Release", new { jobId = lease.JobId.ToString(), leaseOwner = lease.Owner, maxReleases = limits.MaxReleases, maxAttempts = limits.MaxAttempts, now = FormatTime(now) }, ct)
            .ConfigureAwait(false)) is [var left] ? ParseCode<JobStatus>(left.Status) : null;

    public async Task<bool> FailAsync(JobLease lease, JobFailure failure, DateTimeOffset now, CancellationToken ct) =>
        (await LeaveAsync("Job.Fail", new
        {
            jobId = lease.JobId.ToString(),
            leaseOwner = lease.Owner,
            errorCode = failure.ErrorCode,
            status = Code(failure.DeadLetter ? JobStatus.DeadLetter : JobStatus.Pending),
            nextAttemptAt = FormatTime(failure.NextAttemptAt),
            completedAt = failure.DeadLetter ? FormatTime(now) : null,
        }, ct).ConfigureAwait(false)).Count == 1;

    public Task<bool> DeferAsync(JobLease lease, string errorCode, DateTimeOffset nextAttemptAt, CancellationToken ct) =>
        ChangesOneAsync("Job.Defer", new { jobId = lease.JobId.ToString(), leaseOwner = lease.Owner, errorCode, nextAttemptAt = FormatTime(nextAttemptAt) }, ct);

    public async Task<(int Reclaimed, int DeadLettered)> ReclaimExpiredAsync(int maxAttempts, DateTimeOffset now, DateTimeOffset retryAt, CancellationToken ct)
    {
        var left = await LeaveAsync("Job.ReclaimExpired", new { maxAttempts, now = FormatTime(now), retryAt = FormatTime(retryAt) }, ct).ConfigureAwait(false);
        var deadLettered = left.Count(job => job.IsDead);
        return (left.Count - deadLettered, deadLettered);
    }

    private async Task<List<LeftRow>> LeaveAsync(string sql, object args, CancellationToken ct)
    {
        using var durable = WriteDurability.Durable();
        return await db.WriteAsync(async (c, tx) =>
        {
            var left = (await c.QueryAsync<LeftRow>(new CommandDefinition(db.Sql[sql], args, tx, cancellationToken: ct)).ConfigureAwait(false)).ToList();
            await TellOwnersAsync(tx, left, ct).ConfigureAwait(false);
            return left;
        }, ct).ConfigureAwait(false);
    }

    private async Task TellOwnersAsync(SqliteTransaction tx, List<LeftRow> left, CancellationToken ct)
    {
        foreach (var owner in _owners.Where(_ => left.Exists(job => job.IsDead))) await owner.FailDeadLetteredAsync(tx, ct).ConfigureAwait(false);
        var cases = left.Where(job => job.HasEnded).Select(job => job.CaseId).OfType<string>().Distinct();
        foreach (var (caseId, owner) in cases.SelectMany(caseId => _owners.Select(owner => (caseId, owner)))) await owner.CaseJobEndedAsync(tx, caseId, ct).ConfigureAwait(false);
    }

    private async Task<bool> ChangesOneAsync(string sql, object args, CancellationToken ct) =>
        await db.WriteAsync((c, tx) => c.ExecuteAsync(new CommandDefinition(db.Sql[sql], args, tx, cancellationToken: ct)), ct).ConfigureAwait(false) == 1;
}

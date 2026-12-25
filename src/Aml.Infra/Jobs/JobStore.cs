using System.Data.Common;
using Aml.Core.SharedKernel.Ids;
using Aml.Infra.Persistence;
using Aml.Services.Ports;
using Dapper;
using Microsoft.Data.Sqlite;
using static Aml.Core.SharedKernel.EnumCodes;
using static Aml.Infra.Persistence.SqliteValues;

namespace Aml.Infra.Jobs;

public sealed class JobStore(SqliteDatabase db, IEnumerable<IJobOwner> owners) : IJobStore
{
    private readonly IReadOnlyList<IJobOwner> _owners = [.. owners];

    private sealed record ClaimedRow(string JobId, string JobType, long AttemptCount, string Payload, string NextAttemptAt);

    private sealed record ItemRow(string JobId, string? IdempotencyKey, string Status, long AttemptCount,
        string? CaseId, long? AnalysisRevision, string? ErrorCode, string? CompletedAt, string CreatedAt, string? BatchId);

    // Settable properties: with no rows the COUNT column has no type a constructor match could use.
    private sealed class CountRow
    {
        public string Status { get; set; } = "";
        public long Items { get; set; }
    }

    public Task<IReadOnlyList<JobId>> EnqueueAsync(IReadOnlyList<NewJob> jobs, DateTimeOffset now, CancellationToken ct) =>
        db.WriteAsync<IReadOnlyList<JobId>>(async (c, tx) =>
        {
            var at = FormatTime(now);
            var tried = new List<(JobId JobId, bool Queued)>();
            foreach (var job in jobs) tried.Add((job.JobId, await EnqueueOrReplaceDeadAsync(c, tx, job, at, ct).ConfigureAwait(false)));
            return [.. tried.Where(t => t.Queued).Select(t => t.JobId)];
        }, ct);

    private async Task<bool> EnqueueOrReplaceDeadAsync(SqliteConnection c, SqliteTransaction tx, NewJob job, string at, CancellationToken ct) =>
        await TryEnqueueAsync(db, c, tx, job, at, ct).ConfigureAwait(false)
        || (await c.ExecuteAsync(new CommandDefinition(db.Sql["Job.GiveUpKey"], new { idempotencyKey = job.IdempotencyKey.ToString() }, tx, cancellationToken: ct)).ConfigureAwait(false) == 1
            && await TryEnqueueAsync(db, c, tx, job, at, ct).ConfigureAwait(false));

    /// <summary>The one way any store enqueues: a pending job; false when one is already queued under its idempotency key or
    /// its id (only this statement is rolled back).</summary>
    internal static async Task<bool> TryEnqueueAsync(SqliteDatabase db, SqliteConnection c, DbTransaction? tx, NewJob job, string now, CancellationToken ct)
    {
        try
        {
            await c.ExecuteAsync(new CommandDefinition(db.Sql["Job.Enqueue"], new
            {
                jobId = job.JobId.ToString(),
                jobType = job.JobType,
                batchId = job.BatchId.ToString(),
                idempotencyKey = job.IdempotencyKey.ToString(),
                payload = job.Payload,
                caseId = job.CaseId?.ToString(),
                now,
            }, tx, cancellationToken: ct)).ConfigureAwait(false);
            return true;
        }
        catch (SqliteException e) when (e.SqliteExtendedErrorCode is SqliteDatabase.SqliteUniqueViolation or SqliteDatabase.SqlitePrimaryKeyViolation)
        {
            return false;
        }
    }

    public Task<IReadOnlyList<ClaimedJob>> ClaimAsync(string leaseOwner, int take, DateTimeOffset now, DateTimeOffset leaseExpiry, CancellationToken ct) =>
        db.WriteAsync<IReadOnlyList<ClaimedJob>>(async (c, tx) =>
        {
            var ids = await c.QueryAsync<string>(new CommandDefinition(db.Sql["Job.ListClaimable"], new { now = FormatTime(now), take }, tx, cancellationToken: ct)).ConfigureAwait(false);
            var claimed = new List<ClaimedJob?>();
            foreach (var jobId in ids) claimed.Add(await TryClaimAsync(c, tx, jobId, leaseOwner, leaseExpiry, ct).ConfigureAwait(false));
            return [.. claimed.OfType<ClaimedJob>()];
        }, ct);

    // Optimistic claim: another process may have taken it since the list was read; null then.
    private async Task<ClaimedJob?> TryClaimAsync(SqliteConnection c, SqliteTransaction tx, string jobId, string leaseOwner, DateTimeOffset leaseExpiry, CancellationToken ct)
    {
        var won = await c.ExecuteAsync(new CommandDefinition(db.Sql["Job.Claim"],
            new { jobId, leaseOwner, leaseExpiry = FormatTime(leaseExpiry) }, tx, cancellationToken: ct)).ConfigureAwait(false);
        if (won != 1) return null;
        var row = await c.QuerySingleAsync<ClaimedRow>(new CommandDefinition(db.Sql["Job.GetClaimed"], new { jobId }, tx, cancellationToken: ct)).ConfigureAwait(false);
        return new ClaimedJob(new JobId(row.JobId), row.JobType, (int)row.AttemptCount, row.Payload, leaseOwner, ParseTime(row.NextAttemptAt));
    }

    public Task<bool> RenewLeaseAsync(JobId jobId, string leaseOwner, DateTimeOffset leaseExpiry, CancellationToken ct) =>
        ChangesOneAsync("Job.RenewLease", new { jobId = jobId.ToString(), leaseOwner, leaseExpiry = FormatTime(leaseExpiry) }, ct);

    public Task<bool> CompleteAsync(JobId jobId, string leaseOwner, CaseId? caseId, int? revision, DateTimeOffset now, CancellationToken ct) =>
        ChangesOneAsync("Job.Complete", new { jobId = jobId.ToString(), leaseOwner, caseId = caseId?.ToString(), revision, now = FormatTime(now) }, ct);

    public async Task<JobStatus?> ReleaseAsync(JobId jobId, string leaseOwner, int maxReleases, int maxAttempts, DateTimeOffset now, CancellationToken ct) =>
        (await StatusesAsync("Job.Release", new { jobId = jobId.ToString(), leaseOwner, maxReleases, maxAttempts, now = FormatTime(now) }, ct).ConfigureAwait(false)) is [var status] ? status : null;

    public Task<bool> FailAsync(JobId jobId, string leaseOwner, bool deadLetter, string errorCode, DateTimeOffset nextAttemptAt, DateTimeOffset now, CancellationToken ct) =>
        db.WriteAsync(async (c, tx) =>
        {
            var changed = await c.ExecuteAsync(new CommandDefinition(db.Sql["Job.Fail"], new
            {
                jobId = jobId.ToString(),
                leaseOwner,
                errorCode,
                status = Code(deadLetter ? JobStatus.DeadLetter : JobStatus.Pending),
                nextAttemptAt = FormatTime(nextAttemptAt),
                completedAt = deadLetter ? FormatTime(now) : null,
            }, tx, cancellationToken: ct)).ConfigureAwait(false) == 1;
            if (changed && deadLetter) await FailWorkOfDeadJobsAsync(c, tx, ct).ConfigureAwait(false);
            return changed;
        }, ct);

    // Every path that dead-letters a job calls this in its transaction, so no owner's row is left waiting behind a dead job.
    private async Task FailWorkOfDeadJobsAsync(SqliteConnection c, SqliteTransaction tx, CancellationToken ct)
    {
        foreach (var owner in _owners) await owner.FailDeadLetteredAsync(c, tx, ct).ConfigureAwait(false);
    }

    public Task<bool> DeferAsync(JobId jobId, string leaseOwner, string errorCode, DateTimeOffset nextAttemptAt, CancellationToken ct) =>
        ChangesOneAsync("Job.Defer", new { jobId = jobId.ToString(), leaseOwner, errorCode, nextAttemptAt = FormatTime(nextAttemptAt) }, ct);

    public async Task<(int Reclaimed, int DeadLettered)> ReclaimExpiredAsync(int maxAttempts, DateTimeOffset now, DateTimeOffset retryAt, CancellationToken ct)
    {
        var statuses = await StatusesAsync("Job.ReclaimExpired", new { maxAttempts, now = FormatTime(now), retryAt = FormatTime(retryAt) }, ct).ConfigureAwait(false);
        var deadLettered = statuses.Count(s => s == JobStatus.DeadLetter);
        return (statuses.Count - deadLettered, deadLettered);
    }

    private Task<List<JobStatus>> StatusesAsync(string sql, object args, CancellationToken ct) =>
        db.WriteAsync(async (c, tx) =>
        {
            var statuses = (await c.QueryAsync<string>(new CommandDefinition(db.Sql[sql], args, tx, cancellationToken: ct)).ConfigureAwait(false))
                .Select(ParseCode<JobStatus>).ToList();
            if (statuses.Contains(JobStatus.DeadLetter)) await FailWorkOfDeadJobsAsync(c, tx, ct).ConfigureAwait(false);
            return statuses;
        }, ct);

    private async Task<bool> ChangesOneAsync(string sql, object args, CancellationToken ct) => await ExecuteAsync(sql, args, ct).ConfigureAwait(false) == 1;

    private Task<int> ExecuteAsync(string sql, object args, CancellationToken ct) =>
        db.WriteAsync((c, tx) => c.ExecuteAsync(new CommandDefinition(db.Sql[sql], args, tx, cancellationToken: ct)), ct);

    public async Task<IReadOnlyList<JobItem>> ListItemsAsync(BatchId batchId, CancellationToken ct,
        IReadOnlyCollection<JobStatus>? statuses = null, (DateTimeOffset At, string Id)? after = null, int limit = int.MaxValue)
    {
        await using var c = await db.OpenAsync(ct).ConfigureAwait(false);
        var rows = await c.QueryAsync<ItemRow>(new CommandDefinition(db.Sql["Job.ListItems"], new
        {
            batchId = batchId.ToString(),
            allStatuses = statuses is null,
            statuses = (statuses ?? []).Select(s => Code(s)).DefaultIfEmpty("").ToArray(),
            afterAt = after is { } a ? FormatTime(a.At) : null,
            afterId = after?.Id,
            limit,
        }, cancellationToken: ct)).ConfigureAwait(false);
        return rows.Select(Item).ToList();
    }

    public async Task<(BatchId? BatchId, JobItem Item)?> GetByKeyAsync(IdempotencyKey idempotencyKey, CancellationToken ct)
    {
        await using var c = await db.OpenAsync(ct).ConfigureAwait(false);
        var row = await c.QuerySingleOrDefaultAsync<ItemRow>(new CommandDefinition(db.Sql["Job.GetByKey"], new { idempotencyKey = idempotencyKey.ToString() }, cancellationToken: ct)).ConfigureAwait(false);
        return row is null ? null : (row.BatchId is null ? null : new BatchId(row.BatchId), Item(row));
    }

    private static JobItem Item(ItemRow r) => new(new JobId(r.JobId), r.IdempotencyKey is null ? null : new IdempotencyKey(r.IdempotencyKey), ParseCode<JobStatus>(r.Status), (int)r.AttemptCount,
        r.CaseId is null ? null : new CaseId(r.CaseId), (int?)r.AnalysisRevision, r.ErrorCode, r.CompletedAt is null ? null : ParseTime(r.CompletedAt), ParseTime(r.CreatedAt));

    public async Task<IReadOnlyDictionary<JobStatus, int>> CountsAsync(BatchId batchId, CancellationToken ct)
    {
        await using var c = await db.OpenAsync(ct).ConfigureAwait(false);
        var rows = await c.QueryAsync<CountRow>(new CommandDefinition(db.Sql["Job.Counts"], new { batchId = batchId.ToString() }, cancellationToken: ct)).ConfigureAwait(false);
        return rows.ToDictionary(r => ParseCode<JobStatus>(r.Status), r => (int)r.Items);
    }

    // The owners before the jobs leave DEAD_LETTER, in the same transaction, so GET never shows FAILED for a search run being retried.
    public Task<int> RerunAsync(BatchId batchId, DateTimeOffset now, CancellationToken ct) =>
        db.WriteAsync(async (c, tx) =>
        {
            foreach (var owner in _owners) await owner.RequeueRerunAsync(c, tx, batchId, ct).ConfigureAwait(false);
            return await c.ExecuteAsync(new CommandDefinition(db.Sql["Job.Rerun"], new { batchId = batchId.ToString(), now = FormatTime(now) }, tx, cancellationToken: ct)).ConfigureAwait(false);
        }, ct);
}

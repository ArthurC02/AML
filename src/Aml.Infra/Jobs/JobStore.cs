using System.Data.Common;
using Aml.Services.Ports;
using Aml.Infra.Persistence;
using Dapper;
using Microsoft.Data.Sqlite;
using static Aml.Core.Shared.EnumCodes;
using static Aml.Infra.Persistence.SqliteValues;

namespace Aml.Infra.Jobs;

public sealed class JobStore(SqliteDatabase db) : IJobStore
{
    private sealed record ClaimedRow(string JobId, string JobType, long AttemptCount, string Payload);

    private sealed record ItemRow(string JobId, string IdempotencyKey, string Status, long AttemptCount,
        string? CaseId, long? AnalysisRevision, string? ErrorCode, string? CompletedAt, string CreatedAt, string BatchId);

    // Settable properties: with no rows the COUNT column has no type a constructor match could use.
    private sealed class CountRow
    {
        public string Status { get; set; } = "";
        public long Items { get; set; }
    }

    public Task<IReadOnlyList<string>> EnqueueAsync(IReadOnlyList<NewJob> jobs, DateTimeOffset now, CancellationToken ct) =>
        db.WriteAsync<IReadOnlyList<string>>(async (c, tx) =>
        {
            var at = FormatTime(now);
            var queued = new List<string>();
            foreach (var job in jobs)
                if (await TryEnqueueAsync(db, c, tx, job, at, ct).ConfigureAwait(false)) queued.Add(job.JobId);
            return queued;
        }, ct);

    /// <summary>Inserts a pending job; false when one is already queued under its idempotency key (only this statement is rolled back).</summary>
    internal static async Task<bool> TryEnqueueAsync(SqliteDatabase db, SqliteConnection c, DbTransaction? tx, NewJob job, string now, CancellationToken ct)
    {
        try
        {
            await c.ExecuteAsync(new CommandDefinition(db.Sql["Batch.Enqueue"], new
            {
                jobId = job.JobId,
                jobType = job.JobType,
                batchId = job.BatchId,
                idempotencyKey = job.IdempotencyKey,
                payload = job.Payload,
                caseId = job.CaseId,
                now,
            }, tx, cancellationToken: ct)).ConfigureAwait(false);
            return true;
        }
        catch (SqliteException e) when (e.SqliteExtendedErrorCode == SqliteDatabase.SqliteUniqueViolation)
        {
            return false;
        }
    }

    public Task<IReadOnlyList<ClaimedJob>> ClaimAsync(string leaseOwner, int take, DateTimeOffset now, DateTimeOffset leaseExpiry, CancellationToken ct) =>
        db.WriteAsync<IReadOnlyList<ClaimedJob>>(async (c, tx) =>
        {
            var ids = await c.QueryAsync<string>(new CommandDefinition(db.Sql["Batch.ListClaimable"], new { now = FormatTime(now), take }, tx, cancellationToken: ct)).ConfigureAwait(false);
            var claimed = new List<ClaimedJob>();
            foreach (var jobId in ids)
            {
                // Optimistic claim: another process may have taken it since the list was read.
                var won = await c.ExecuteAsync(new CommandDefinition(db.Sql["Batch.Claim"],
                    new { jobId, leaseOwner, leaseExpiry = FormatTime(leaseExpiry) }, tx, cancellationToken: ct)).ConfigureAwait(false);
                if (won != 1) continue;
                var row = await c.QuerySingleAsync<ClaimedRow>(new CommandDefinition(db.Sql["Batch.GetClaimed"], new { jobId }, tx, cancellationToken: ct)).ConfigureAwait(false);
                claimed.Add(new ClaimedJob(row.JobId, row.JobType, (int)row.AttemptCount, row.Payload, leaseOwner));
            }
            return claimed;
        }, ct);

    public Task<bool> RenewLeaseAsync(string jobId, string leaseOwner, DateTimeOffset leaseExpiry, CancellationToken ct) =>
        ChangesOneAsync("Batch.RenewLease", new { jobId, leaseOwner, leaseExpiry = FormatTime(leaseExpiry) }, ct);

    public Task<bool> CompleteAsync(string jobId, string leaseOwner, string? caseId, int? revision, DateTimeOffset now, CancellationToken ct) =>
        ChangesOneAsync("Batch.Complete", new { jobId, leaseOwner, caseId, revision, now = FormatTime(now) }, ct);

    public async Task<JobStatus?> ReleaseAsync(string jobId, string leaseOwner, int maxReleases, int maxAttempts, DateTimeOffset now, CancellationToken ct) =>
        (await StatusesAsync("Batch.Release", new { jobId, leaseOwner, maxReleases, maxAttempts, now = FormatTime(now) }, ct).ConfigureAwait(false)) is [var status] ? status : null;

    public Task<bool> FailAsync(string jobId, string leaseOwner, bool deadLetter, string errorCode, DateTimeOffset nextAttemptAt, DateTimeOffset now, CancellationToken ct) =>
        db.WriteAsync(async (c, tx) =>
        {
            var changed = await c.ExecuteAsync(new CommandDefinition(db.Sql["Batch.Fail"], new
            {
                jobId,
                leaseOwner,
                errorCode,
                status = Code(deadLetter ? JobStatus.DeadLetter : JobStatus.Pending),
                nextAttemptAt = FormatTime(nextAttemptAt),
                completedAt = deadLetter ? FormatTime(now) : null,
            }, tx, cancellationToken: ct)).ConfigureAwait(false) == 1;
            if (changed && deadLetter) await FailWorkOfDeadJobsAsync(c, tx, ct).ConfigureAwait(false);
            return changed;
        }, ct);

    // Every path that dead-letters a job (Fail at the last attempt or at once, ReclaimExpired, Release past the limit) calls
    // this in its own transaction: the page of a dead FETCH_PAGE job is FAILED with the job's error code, never left PENDING
    // (external-sources.md#received-url-source-2), and so is the search run of a dead SEARCH_WEB job (#grounding-search-source-3).
    private async Task FailWorkOfDeadJobsAsync(SqliteConnection c, DbTransaction tx, CancellationToken ct)
    {
        await c.ExecuteAsync(new CommandDefinition(db.Sql["Batch.FailDeadLetteredPages"], null, tx, cancellationToken: ct)).ConfigureAwait(false);
        await c.ExecuteAsync(new CommandDefinition(db.Sql["Batch.FailDeadLetteredSearches"], null, tx, cancellationToken: ct)).ConfigureAwait(false);
    }

    public Task<bool> DeferAsync(string jobId, string leaseOwner, string errorCode, DateTimeOffset nextAttemptAt, CancellationToken ct) =>
        ChangesOneAsync("Batch.Defer", new { jobId, leaseOwner, errorCode, nextAttemptAt = FormatTime(nextAttemptAt) }, ct);

    public async Task<(int Reclaimed, int DeadLettered)> ReclaimExpiredAsync(int maxAttempts, DateTimeOffset now, DateTimeOffset retryAt, CancellationToken ct)
    {
        var statuses = await StatusesAsync("Batch.ReclaimExpired", new { maxAttempts, now = FormatTime(now), retryAt = FormatTime(retryAt) }, ct).ConfigureAwait(false);
        var deadLettered = statuses.Count(s => s == JobStatus.DeadLetter);
        return (statuses.Count - deadLettered, deadLettered);
    }

    // The new status of each job an UPDATE ... RETURNING status changed; a job it dead-lettered fails its page in the same transaction.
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

    public async Task<IReadOnlyList<JobItem>> ListItemsAsync(string batchId, CancellationToken ct,
        IReadOnlyCollection<JobStatus>? statuses = null, (DateTimeOffset At, string Id)? after = null, int limit = int.MaxValue)
    {
        await using var c = await db.OpenAsync(ct).ConfigureAwait(false);
        var rows = await c.QueryAsync<ItemRow>(new CommandDefinition(db.Sql["Batch.ListItems"], new
        {
            batchId,
            allStatuses = statuses is null,
            statuses = (statuses ?? []).Select(s => Code(s)).DefaultIfEmpty("").ToArray(),
            afterAt = after is { } a ? FormatTime(a.At) : null,
            afterId = after?.Id,
            limit,
        }, cancellationToken: ct)).ConfigureAwait(false);
        return rows.Select(Item).ToList();
    }

    public async Task<(string BatchId, JobItem Item)?> GetByKeyAsync(string idempotencyKey, CancellationToken ct)
    {
        await using var c = await db.OpenAsync(ct).ConfigureAwait(false);
        var row = await c.QuerySingleOrDefaultAsync<ItemRow>(new CommandDefinition(db.Sql["Batch.GetByKey"], new { idempotencyKey }, cancellationToken: ct)).ConfigureAwait(false);
        return row is null ? null : (row.BatchId, Item(row));
    }

    private static JobItem Item(ItemRow r) => new(r.JobId, r.IdempotencyKey, ParseCode<JobStatus>(r.Status), (int)r.AttemptCount,
        r.CaseId, (int?)r.AnalysisRevision, r.ErrorCode, r.CompletedAt is null ? null : ParseTime(r.CompletedAt), ParseTime(r.CreatedAt));

    public async Task<IReadOnlyDictionary<JobStatus, int>> CountsAsync(string batchId, CancellationToken ct)
    {
        await using var c = await db.OpenAsync(ct).ConfigureAwait(false);
        var rows = await c.QueryAsync<CountRow>(new CommandDefinition(db.Sql["Batch.Counts"], new { batchId }, cancellationToken: ct)).ConfigureAwait(false);
        return rows.ToDictionary(r => ParseCode<JobStatus>(r.Status), r => (int)r.Items);
    }

    // In the same transaction, before the jobs leave DEAD_LETTER: each FAILED search run of a rerun SEARCH_WEB job goes back to
    // WAITING (it had searched) or QUEUED, so GET never shows FAILED for a run being retried (#grounding-search-source-3).
    public Task<int> RerunAsync(string batchId, DateTimeOffset now, CancellationToken ct) =>
        db.WriteAsync(async (c, tx) =>
        {
            await c.ExecuteAsync(new CommandDefinition(db.Sql["Batch.RequeueRerunSearches"], new { batchId }, tx, cancellationToken: ct)).ConfigureAwait(false);
            return await c.ExecuteAsync(new CommandDefinition(db.Sql["Batch.Rerun"], new { batchId, now = FormatTime(now) }, tx, cancellationToken: ct)).ConfigureAwait(false);
        }, ct);
}

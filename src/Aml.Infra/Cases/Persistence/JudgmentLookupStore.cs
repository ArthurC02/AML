using System.Text.Json;
using Aml.Contracts.Json;
using Aml.Core.Cases.JudgmentLookups;
using Aml.Core.SharedKernel;
using Aml.Core.SharedKernel.Ids;
using Aml.Infra.Jobs;
using Aml.Infra.Persistence;
using Aml.Services.Ports;
using Microsoft.Data.Sqlite;
using static Aml.Infra.Persistence.SqliteValues;

namespace Aml.Infra.Cases.Persistence;

public sealed class JudgmentLookupStore(SqliteDatabase db) : IJudgmentLookupStore, IJobOwner
{
    private sealed record Row(string Status, string? Problem, string? CompletedAt, string RunJson);

    private readonly JobQueue _queue = new(db);

    public Task QueueAsync(JudgmentLookupRun run, NewJob job, CancellationToken ct) =>
        db.WriteAsync(async tx =>
        {
            if (!await _queue.TryEnqueueAsync(tx, job, FormatTime(run.RequestedAt), ct).ConfigureAwait(false))
                throw new InvalidOperationException($"Lookup {run.LookupId}: its job is already queued");
            return await tx.ExecuteAsync(db.Sql["JudgmentLookup.InsertRun"], Args(run), ct).ConfigureAwait(false);
        }, ct);

    public Task<JudgmentLookupRun?> GetAsync(LookupId lookupId, CancellationToken ct) => ReadAsync("JudgmentLookup.GetRun", new { lookupId = lookupId.ToString() }, ct);

    public Task<JudgmentLookupRun?> LatestAsync(CaseId caseId, CancellationToken ct) => ReadAsync("JudgmentLookup.LatestRun", new { caseId = caseId.ToString() }, ct);

    private async Task<JudgmentLookupRun?> ReadAsync(string statement, object args, CancellationToken ct)
    {
        if (await db.OneAsync<Row>(statement, args, ct).ConfigureAwait(false) is not { } row) return null;
        return JsonSerializer.Deserialize<JudgmentLookupRun>(row.RunJson, AmlJson.Options)! with
        {
            Status = EnumCodes.ParseCode<LookupRunStatus>(row.Status),
            Problem = row.Problem,
            CompletedAt = row.CompletedAt is null ? null : ParseTime(row.CompletedAt),
        };
    }

    public async Task<bool> SaveAsync(JudgmentLookupRun run, string leaseOwner, CancellationToken ct) =>
        await db.ChangeAsync("JudgmentLookup.SaveRun", Args(run, leaseOwner), ct).ConfigureAwait(false) == 1;

    Task IJobOwner.FailDeadLetteredAsync(SqliteTransaction tx, CancellationToken ct) => tx.ExecuteAsync(db.Sql["JudgmentLookup.FailDeadLettered"], null, ct);

    private static object Args(JudgmentLookupRun run, string? leaseOwner = null) => new
    {
        leaseOwner,
        lookupId = run.LookupId.ToString(),
        caseId = run.CaseId.ToString(),
        status = EnumCodes.Code(run.Status),
        problem = run.Problem,
        jobId = run.JobId.ToString(),
        requestedAt = FormatTime(run.RequestedAt),
        completedAt = run.CompletedAt is { } at ? FormatTime(at) : null,
        runJson = JsonSerializer.Serialize(run, AmlJson.Options),
    };
}

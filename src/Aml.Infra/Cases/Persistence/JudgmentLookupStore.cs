using System.Text.Json;
using Aml.Contracts.Json;
using Aml.Core.Cases.JudgmentLookups;
using Aml.Core.SharedKernel;
using Aml.Core.SharedKernel.Ids;
using Aml.Infra.Jobs;
using Aml.Infra.Persistence;
using Aml.Services.Ports;
using Dapper;
using Microsoft.Data.Sqlite;
using static Aml.Infra.Persistence.SqliteValues;

namespace Aml.Infra.Cases.Persistence;

public sealed class JudgmentLookupStore(SqliteDatabase db) : IJudgmentLookupStore, IJobOwner
{
    private sealed record Row(string Status, string? Problem, string? CompletedAt, string RunJson);

    // Transactional outbox: the run and its job commit together, or neither does.
    public Task QueueAsync(JudgmentLookupRun run, NewJob job, CancellationToken ct) =>
        db.WriteAsync(async (c, tx) =>
        {
            if (!await JobStore.TryEnqueueAsync(db, c, tx, job, FormatTime(run.RequestedAt), ct).ConfigureAwait(false))
                throw new InvalidOperationException($"Lookup {run.LookupId}: its job is already queued");
            await c.ExecuteAsync(new CommandDefinition(db.Sql["JudgmentLookup.InsertRun"], Args(run), tx, cancellationToken: ct)).ConfigureAwait(false);
            return 0;
        }, ct);

    public Task<JudgmentLookupRun?> GetAsync(LookupId lookupId, CancellationToken ct) => ReadAsync("JudgmentLookup.GetRun", new { lookupId = lookupId.ToString() }, ct);

    public Task<JudgmentLookupRun?> LatestAsync(CaseId caseId, CancellationToken ct) => ReadAsync("JudgmentLookup.LatestRun", new { caseId = caseId.ToString() }, ct);

    private async Task<JudgmentLookupRun?> ReadAsync(string statement, object args, CancellationToken ct)
    {
        await using var c = await db.OpenAsync(ct).ConfigureAwait(false);
        var row = await c.QuerySingleOrDefaultAsync<Row>(new CommandDefinition(db.Sql[statement], args, cancellationToken: ct)).ConfigureAwait(false);
        // The columns win over the JSON: the job store fails a run behind a dead job in them alone.
        return row is null ? null : JsonSerializer.Deserialize<JudgmentLookupRun>(row.RunJson, AmlJson.Options)! with
        {
            Status = EnumCodes.ParseCode<LookupRunStatus>(row.Status),
            Problem = row.Problem,
            CompletedAt = row.CompletedAt is null ? null : ParseTime(row.CompletedAt),
        };
    }

    public async Task<bool> SaveAsync(JudgmentLookupRun run, string leaseOwner, CancellationToken ct) =>
        await db.WriteAsync((c, tx) => c.ExecuteAsync(new CommandDefinition(db.Sql["JudgmentLookup.SaveRun"], Args(run, leaseOwner), tx, cancellationToken: ct)), ct).ConfigureAwait(false) == 1;

    Task IJobOwner.FailDeadLetteredAsync(SqliteConnection c, SqliteTransaction tx, CancellationToken ct) =>
        c.ExecuteAsync(new CommandDefinition(db.Sql["JudgmentLookup.FailDeadLettered"], null, tx, cancellationToken: ct));

    Task IJobOwner.RequeueRerunAsync(SqliteConnection c, SqliteTransaction tx, BatchId batchId, CancellationToken ct) =>
        c.ExecuteAsync(new CommandDefinition(db.Sql["JudgmentLookup.RequeueRerun"], new { batchId = batchId.ToString() }, tx, cancellationToken: ct));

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

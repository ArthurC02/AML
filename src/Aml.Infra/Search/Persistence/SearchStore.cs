using System.Text.Json;
using Aml.Contracts.Json;
using Aml.Core.Search;
using Aml.Core.SharedKernel;
using Aml.Core.SharedKernel.Ids;
using Aml.Infra.Jobs;
using Aml.Infra.Persistence;
using Aml.Services.Ports;
using Dapper;
using Microsoft.Data.Sqlite;
using static Aml.Infra.Persistence.SqliteValues;

namespace Aml.Infra.Search.Persistence;

public sealed class SearchStore(SqliteDatabase db) : ISearchStore, IJobOwner
{
    private sealed record Row(string Status, string? Problem, string? CompletedAt, string RunJson);

    // Transactional outbox: the run and its job commit together, or neither does.
    public Task QueueAsync(SearchRun run, NewJob job, CancellationToken ct) =>
        db.WriteAsync(async (c, tx) =>
        {
            if (!await JobStore.TryEnqueueAsync(db, c, tx, job, FormatTime(run.RequestedAt), ct).ConfigureAwait(false))
                throw new InvalidOperationException($"Search {run.SearchId}: its job is already queued");
            await c.ExecuteAsync(new CommandDefinition(db.Sql["Search.InsertRun"], Args(run), tx, cancellationToken: ct)).ConfigureAwait(false);
            return 0;
        }, ct);

    public Task<SearchRun?> GetAsync(SearchId searchId, CancellationToken ct) => ReadAsync("Search.GetRun", new { searchId = searchId.ToString() }, ct);

    public Task<SearchRun?> LatestAsync(CaseId caseId, CancellationToken ct) => ReadAsync("Search.LatestRun", new { caseId = caseId.ToString() }, ct);

    private async Task<SearchRun?> ReadAsync(string statement, object args, CancellationToken ct)
    {
        await using var c = await db.OpenAsync(ct).ConfigureAwait(false);
        var row = await c.QuerySingleOrDefaultAsync<Row>(new CommandDefinition(db.Sql[statement], args, cancellationToken: ct)).ConfigureAwait(false);
        if (row is null) return null;
        // The columns win over the JSON: the job store fails a run behind a dead job in them alone.
        return JsonSerializer.Deserialize<SearchRun>(row.RunJson, AmlJson.Options)! with
        {
            Status = EnumCodes.ParseCode<SearchRunStatus>(row.Status),
            Problem = row.Problem,
            CompletedAt = row.CompletedAt is null ? null : ParseTime(row.CompletedAt),
        };
    }

    public async Task<bool> SaveAsync(SearchRun run, string leaseOwner, CancellationToken ct) =>
        await db.WriteAsync((c, tx) => c.ExecuteAsync(new CommandDefinition(db.Sql["Search.SaveRun"], Args(run, leaseOwner), tx, cancellationToken: ct)), ct).ConfigureAwait(false) == 1;

    public async Task<bool> SaveIntentAsync(SearchId searchId, SearchWriteIntent intent, string leaseOwner, CancellationToken ct) =>
        await db.WriteAsync((c, tx) => c.ExecuteAsync(new CommandDefinition(db.Sql["Search.SaveWriteIntent"],
            new { searchId = searchId.ToString(), writeIntent = JsonSerializer.Serialize(intent, AmlJson.Options), leaseOwner }, tx, cancellationToken: ct)), ct).ConfigureAwait(false) == 1;

    public async Task<SearchWriteIntent?> GetIntentAsync(SearchId searchId, CancellationToken ct)
    {
        await using var c = await db.OpenAsync(ct).ConfigureAwait(false);
        var json = await c.QuerySingleOrDefaultAsync<string?>(new CommandDefinition(db.Sql["Search.GetWriteIntent"], new { searchId = searchId.ToString() }, cancellationToken: ct)).ConfigureAwait(false);
        return json is null ? null : JsonSerializer.Deserialize<SearchWriteIntent>(json, AmlJson.Options);
    }

    Task IJobOwner.FailDeadLetteredAsync(SqliteConnection c, SqliteTransaction tx, CancellationToken ct) =>
        c.ExecuteAsync(new CommandDefinition(db.Sql["Search.FailDeadLettered"], null, tx, cancellationToken: ct));

    Task IJobOwner.RequeueRerunAsync(SqliteConnection c, SqliteTransaction tx, BatchId batchId, CancellationToken ct) =>
        c.ExecuteAsync(new CommandDefinition(db.Sql["Search.RequeueRerun"], new { batchId = batchId.ToString() }, tx, cancellationToken: ct));

    private static object Args(SearchRun run, string? leaseOwner = null) => new
    {
        leaseOwner,
        searchId = run.SearchId.ToString(),
        caseId = run.CaseId.ToString(),
        status = EnumCodes.Code(run.Status),
        problem = run.Problem,
        jobId = run.JobId.ToString(),
        requestedAt = FormatTime(run.RequestedAt),
        completedAt = run.CompletedAt is { } at ? FormatTime(at) : null,
        runJson = JsonSerializer.Serialize(run, AmlJson.Options),
    };
}

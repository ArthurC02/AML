using System.Text.Json;
using Aml.Contracts.Json;
using Aml.Core.Search;
using Aml.Core.SharedKernel;
using Aml.Core.SharedKernel.Ids;
using Aml.Infra.Jobs;
using Aml.Infra.Persistence;
using Aml.Services.Ports;
using Microsoft.Data.Sqlite;
using static Aml.Infra.Persistence.SqliteValues;

namespace Aml.Infra.Search.Persistence;

public sealed class SearchStore(SqliteDatabase db) : ISearchStore, IJobOwner
{
    private sealed record Row(string Status, string? Problem, string? CompletedAt, string RunJson);

    private readonly JobQueue _queue = new(db);

    public Task QueueAsync(SearchRun run, NewJob job, CancellationToken ct) =>
        db.WriteAsync(async tx =>
        {
            if (!await _queue.TryEnqueueAsync(tx, job, FormatTime(run.RequestedAt), ct).ConfigureAwait(false))
                throw new InvalidOperationException($"Search {run.SearchId}: its job is already queued");
            return await tx.ExecuteAsync(db.Sql["Search.InsertRun"], Args(run), ct).ConfigureAwait(false);
        }, ct);

    public Task<SearchRun?> GetAsync(SearchId searchId, CancellationToken ct) => ReadAsync("Search.GetRun", new { searchId = searchId.ToString() }, ct);

    public Task<SearchRun?> LatestAsync(CaseId caseId, CancellationToken ct) => ReadAsync("Search.LatestRun", new { caseId = caseId.ToString() }, ct);

    private async Task<SearchRun?> ReadAsync(string statement, object args, CancellationToken ct)
    {
        if (await db.OneAsync<Row>(statement, args, ct).ConfigureAwait(false) is not { } row) return null;
        return JsonSerializer.Deserialize<SearchRun>(row.RunJson, AmlJson.Options)! with
        {
            Status = EnumCodes.ParseCode<SearchRunStatus>(row.Status),
            Problem = row.Problem,
            CompletedAt = row.CompletedAt is null ? null : ParseTime(row.CompletedAt),
        };
    }

    public async Task<bool> SaveAsync(SearchRun run, string leaseOwner, CancellationToken ct) =>
        await db.ChangeAsync("Search.SaveRun", Args(run, leaseOwner), ct).ConfigureAwait(false) == 1;

    public async Task<bool> SaveIntentAsync(SearchId searchId, SearchWriteIntent intent, string leaseOwner, CancellationToken ct) =>
        await db.ChangeAsync("Search.SaveWriteIntent", new { searchId = searchId.ToString(), writeIntent = JsonSerializer.Serialize(intent, AmlJson.Options), leaseOwner }, ct)
            .ConfigureAwait(false) == 1;

    public async Task<SearchWriteIntent?> GetIntentAsync(SearchId searchId, CancellationToken ct) =>
        await db.OneAsync<string>("Search.GetWriteIntent", new { searchId = searchId.ToString() }, ct).ConfigureAwait(false) is { } json
            ? JsonSerializer.Deserialize<SearchWriteIntent>(json, AmlJson.Options) : null;

    Task IJobOwner.FailDeadLetteredAsync(SqliteTransaction tx, CancellationToken ct) => tx.ExecuteAsync(db.Sql["Search.FailDeadLettered"], null, ct);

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

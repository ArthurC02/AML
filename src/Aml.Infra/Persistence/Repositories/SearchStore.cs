using System.Text.Json;
using Aml.Core.Cases;
using Aml.Core.Pages;
using Aml.Services.Ports;
using Aml.Core.Shared;
using Aml.Infra.Jobs;
using Dapper;
using static Aml.Infra.Persistence.SqliteValues;

namespace Aml.Infra.Persistence.Repositories;

public sealed class SearchStore(SqliteDatabase db) : ISearchStore
{
    private sealed record Row(string Status, string? Problem, string? CompletedAt, string RunJson);

    // Transactional outbox, as a page's fetch: the run and its job commit together, or neither does.
    public Task QueueAsync(SearchRun run, NewJob job, CancellationToken ct) =>
        db.WriteAsync(async (c, tx) =>
        {
            if (!await JobStore.TryEnqueueAsync(db, c, tx, job, FormatTime(run.RequestedAt), ct).ConfigureAwait(false))
                throw new InvalidOperationException($"Search {run.SearchId}: its job is already queued");
            await c.ExecuteAsync(new CommandDefinition(db.Sql["Case.InsertSearch"], Args(run), tx, cancellationToken: ct)).ConfigureAwait(false);
            return 0;
        }, ct);

    public async Task<SearchRun?> GetAsync(string searchId, CancellationToken ct)
    {
        await using var c = await db.OpenAsync(ct).ConfigureAwait(false);
        var row = await c.QuerySingleOrDefaultAsync<Row>(new CommandDefinition(db.Sql["Case.GetSearch"], new { searchId }, cancellationToken: ct)).ConfigureAwait(false);
        if (row is null) return null;
        // The columns win over the JSON: the job store fails a run behind a dead job in them alone.
        return JsonSerializer.Deserialize<SearchRun>(row.RunJson, CaseJson.Options)! with
        {
            Status = EnumCodes.ParseCode<SearchRunStatus>(row.Status),
            Problem = row.Problem,
            CompletedAt = row.CompletedAt is null ? null : ParseTime(row.CompletedAt),
        };
    }

    public Task SaveAsync(SearchRun run, CancellationToken ct) =>
        db.WriteAsync((c, tx) => c.ExecuteAsync(new CommandDefinition(db.Sql["Case.SaveSearch"], Args(run), tx, cancellationToken: ct)), ct);

    private static object Args(SearchRun run) => new
    {
        searchId = run.SearchId,
        caseId = run.CaseId,
        status = EnumCodes.Code(run.Status),
        problem = run.Problem,
        jobId = run.JobId,
        requestedAt = FormatTime(run.RequestedAt),
        completedAt = run.CompletedAt is { } at ? FormatTime(at) : null,
        runJson = JsonSerializer.Serialize(run, CaseJson.Options),
    };
}

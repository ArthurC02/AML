using Aml.Core.Search;
using Aml.Infra.Persistence;
using Aml.Services.Cases.CaseJobs;
using Aml.Services.Jobs;
using Aml.Services.Search;
using Dapper;

namespace Aml.Tests;

/// <summary>A run's SEARCH_WEB job run without a worker, its job held as a claim holds it.</summary>
internal static class SearchAttempts
{
    public const string Owner = "test-worker";

    public static async Task HoldAsync(this SqliteDatabase db, SearchRun run, CancellationToken ct, string owner = Owner)
    {
        await using var c = await db.OpenAsync(ct);
        await c.ExecuteAsync("UPDATE job SET status = 'RUNNING', lease_owner = @owner WHERE job_id = @jobId", new { owner, jobId = run.JobId.ToString() });
    }

    public static async Task<(CaseId CaseId, int? Revision)> RunHeldAsync(this SqliteDatabase db, CaseSearchJob searches, SearchRun run, CancellationToken ct,
        Func<Task>? beforeWrite = null, string owner = Owner)
    {
        await db.HoldAsync(run, ct, owner);
        return await searches.RunAsync(new SearchJob(run.SearchId), new JobAttempt(run.JobId, "", true, default, beforeWrite ?? (() => Task.CompletedTask), owner), ct);
    }
}

using System.Text.Json;
using Aml.Core.Search;
using Aml.Infra.Persistence;
using Aml.Services.Cases.CaseJobs;
using Aml.Services.Jobs;
using Aml.Services.Search;
using Dapper;

namespace Aml.Tests;

internal static class SearchAttempts
{
    public const string Owner = "test-worker";

    public static async Task HoldAsync(this SqliteDatabase db, JobId job, CancellationToken ct, string owner = Owner)
    {
        await using var c = await db.OpenAsync(ct);
        await c.ExecuteAsync("UPDATE job SET status = 'RUNNING', lease_owner = @owner WHERE job_id = @jobId", new { owner, jobId = job.ToString() });
    }

    public static async Task<JobOutcome.Done> RunHeldAsync(this SqliteDatabase db, CaseSearchJob searches, SearchRun run, CancellationToken ct,
        Func<Task>? beforeWrite = null, string owner = Owner)
    {
        await db.HoldAsync(run.JobId, ct, owner);
        var attempt = new JobAttempt(run.JobId, JsonSerializer.Serialize(new SearchJob(run.SearchId), AmlJson.Options), true, default, beforeWrite ?? (() => Task.CompletedTask), owner);
        return Assert.IsType<JobOutcome.Done>(await searches.RunAsync(attempt, ct));
    }
}

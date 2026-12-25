using Aml.Infra.Cases.Persistence;
using Aml.Infra.Jobs;
using Aml.Infra.Persistence;
using Aml.Infra.PublicTextReading.Persistence;
using Aml.Infra.Search.Persistence;
using Aml.Services.Ports;

namespace Aml.Tests;

internal static class JobStoreExtensions
{
    /// <summary>The job store as the bank host without Platform:Url composes it: the page, search and judgment-lookup stores its owners.</summary>
    public static JobStore Jobs(SqliteDatabase db) => new(db, [new PageStore(db), new SearchStore(db), new JudgmentLookupStore(db)]);

    /// <summary>Queues one job through the product's list enqueue, its ids given as their text; false when its idempotency key is already queued.</summary>
    public static async Task<bool> EnqueueAsync(this IJobStore jobs, string jobId, string jobType, string batchId, string idempotencyKey,
        string payload, DateTimeOffset now, CancellationToken ct) =>
        (await jobs.EnqueueAsync([new NewJob(new(jobId), jobType, new(batchId), new(idempotencyKey), payload)], now, ct)).Count == 1;
}

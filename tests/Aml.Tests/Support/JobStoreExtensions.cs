using Aml.Infra.Cases.Persistence;
using Aml.Infra.Jobs;
using Aml.Infra.Persistence;
using Aml.Infra.PublicTextReading.Persistence;
using Aml.Infra.Search.Persistence;
using Aml.Services.Ports;

namespace Aml.Tests;

internal static class JobStoreExtensions
{
    public static JobStore Jobs(SqliteDatabase db) => new(db, [new DocumentStore(db), new SearchStore(db), new JudgmentLookupStore(db)]);

    public static async Task<bool> EnqueueAsync(this IJobStore jobs, string jobId, string jobType, string batchId, string idempotencyKey,
        string payload, DateTimeOffset now, CancellationToken ct) =>
        (await jobs.EnqueueAsync([new NewJob(new(jobId), jobType, new(batchId), new(idempotencyKey), payload)], now, ct)).Count == 1;
}

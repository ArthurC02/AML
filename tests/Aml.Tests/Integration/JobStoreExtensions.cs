using Aml.Services.Ports;

namespace Aml.Tests.Integration;

internal static class JobStoreExtensions
{
    /// <summary>Queues one job through the product's list enqueue; false when its idempotency key is already queued.</summary>
    public static async Task<bool> EnqueueAsync(this IJobStore jobs, string jobId, string jobType, string batchId, string idempotencyKey,
        string payload, DateTimeOffset now, CancellationToken ct) =>
        (await jobs.EnqueueAsync([new NewJob(jobId, jobType, batchId, idempotencyKey, payload)], now, ct)).Count == 1;
}

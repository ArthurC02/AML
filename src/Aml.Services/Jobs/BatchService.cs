using Aml.Core.SharedKernel.Ids;
using Aml.Services.Host;
using Aml.Services.Ports;

namespace Aml.Services.Jobs;

public sealed record BatchSubmitted(BatchId BatchId, int Queued, IReadOnlyList<BatchDuplicate> Duplicates);

public sealed record BatchDuplicate(IdempotencyKey IdempotencyKey, BatchId? BatchId, JobId JobId, JobStatus Status);

public sealed record BatchStatus(BatchId BatchId, int Pending, int Running, int Succeeded, int DeadLetter, IReadOnlyList<JobItem> Items, string? NextPageToken);

public sealed class BatchService(IJobStore queue, TimeProvider clock)
{
    public static readonly IReadOnlyCollection<JobStatus> NotYetSucceeded = [JobStatus.Pending, JobStatus.Running, JobStatus.DeadLetter];
    public static readonly IReadOnlyCollection<JobStatus> Every = [.. NotYetSucceeded, JobStatus.Succeeded];

    public async Task<BatchSubmitted> SubmitAsync(Func<BatchId, IReadOnlyList<NewJob>> jobsOfBatch, CancellationToken ct)
    {
        var batchId = new BatchId(Guid.CreateVersion7().ToString());
        var jobs = jobsOfBatch(batchId);
        var queued = (await queue.EnqueueAsync(jobs, clock.GetUtcNow(), ct).ConfigureAwait(false)).ToHashSet();
        var duplicates = new List<BatchDuplicate>();
        foreach (var job in jobs.Where(j => !queued.Contains(j.JobId))) duplicates.Add(await HolderAsync(job.IdempotencyKey, ct).ConfigureAwait(false));
        return new BatchSubmitted(batchId, jobs.Count - duplicates.Count, duplicates);
    }

    private async Task<BatchDuplicate> HolderAsync(IdempotencyKey key, CancellationToken ct)
    {
        var (batchId, job) = await queue.GetByKeyAsync(key, ct).ConfigureAwait(false)
            ?? throw new InvalidOperationException("An item was refused as a duplicate, but no job holds its idempotency key.");
        return new BatchDuplicate(key, batchId, job.JobId, job.Status);
    }

    public async Task<BatchStatus?> GetAsync(BatchId batchId, IReadOnlyCollection<JobStatus> listed, PageAsked page, CancellationToken ct)
    {
        var counts = await queue.CountsAsync(batchId, ct).ConfigureAwait(false);
        if (counts.Count == 0) return null;
        var rows = await queue.ListItemsAsync(batchId, listed, page with { Size = page.Size + 1 }, ct).ConfigureAwait(false);
        var (items, next) = PageToken.Page(rows, page.Size, j => (j.CreatedAt, j.JobId.ToString()));
        int Count(JobStatus st) => counts.GetValueOrDefault(st);
        return new BatchStatus(batchId, Count(JobStatus.Pending), Count(JobStatus.Running), Count(JobStatus.Succeeded), Count(JobStatus.DeadLetter), items, next);
    }
}

using Aml.Core.SharedKernel.Ids;
using Aml.Services.Host;
using Aml.Services.Ports;

namespace Aml.Services.Jobs;

public sealed record BatchSubmitted(BatchId BatchId, int Queued, IReadOnlyList<IdempotencyKey> Duplicates);

public enum BatchView { NotYetSucceeded, Every }

public sealed record BatchStatus(BatchId BatchId, int Pending, int Running, int Succeeded, int DeadLetter, IReadOnlyList<JobItem> Items, string? NextPageToken = null);

/// <summary>A batch as its caller sees it: queued, read back, run again; the <see cref="JobDispatcher"/> runs its jobs.</summary>
public sealed class BatchService(IJobStore queue, TimeProvider clock)
{
    /// <param name="jobsOfBatch">The jobs to queue, given the new batch's id.</param>
    public async Task<BatchSubmitted> SubmitAsync(Func<BatchId, IReadOnlyList<NewJob>> jobsOfBatch, CancellationToken ct)
    {
        var batchId = new BatchId(Guid.CreateVersion7().ToString());
        var jobs = jobsOfBatch(batchId);
        var queued = (await queue.EnqueueAsync(jobs, clock.GetUtcNow(), ct).ConfigureAwait(false)).ToHashSet();
        var duplicates = jobs.Where(j => !queued.Contains(j.JobId)).Select(j => j.IdempotencyKey).ToList();
        return new BatchSubmitted(batchId, jobs.Count - duplicates.Count, duplicates);
    }

    public async Task<BatchStatus?> GetAsync(BatchId batchId, CancellationToken ct, BatchView view = BatchView.Every, JobStatus? status = null,
        int pageSize = int.MaxValue - 1, (DateTimeOffset At, string Id)? after = null)
    {
        var counts = await queue.CountsAsync(batchId, ct).ConfigureAwait(false);
        if (counts.Count == 0) return null;
        var rows = await queue.ListItemsAsync(batchId, ct, StatusesToList(view, status), after, pageSize + 1).ConfigureAwait(false);
        var (page, next) = PageToken.Page(rows, pageSize, j => (j.CreatedAt, j.JobId.ToString()));
        int Count(JobStatus st) => counts.GetValueOrDefault(st);
        return new BatchStatus(batchId, Count(JobStatus.Pending), Count(JobStatus.Running), Count(JobStatus.Succeeded), Count(JobStatus.DeadLetter), page, next);
    }

    private static IReadOnlyCollection<JobStatus>? StatusesToList(BatchView view, JobStatus? status) =>
        status is { } only ? [only]
        : view == BatchView.NotYetSucceeded ? [JobStatus.Pending, JobStatus.Running, JobStatus.DeadLetter]
        : null;

    public Task<int> RerunAsync(BatchId batchId, CancellationToken ct) => queue.RerunAsync(batchId, clock.GetUtcNow(), ct);
}

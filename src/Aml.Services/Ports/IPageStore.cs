using Aml.Core.PublicTextReading.Pages;
using Aml.Core.SharedKernel.Ids;

namespace Aml.Services.Ports;

public interface IPageStore
{
    Task<PageUnderJob?> GetAsync(PageId pageId, CancellationToken ct);

    Task<IReadOnlyList<PageUnderJob>> GetAllAsync(IReadOnlyList<PageId> pageIds, CancellationToken ct);

    Task<IReadOnlyList<PageReceipt>> GetReceiptsAsync(IReadOnlyList<PageId> pageIds, CancellationToken ct);

    Task<IReadOnlyList<StoredPage>> SubmittedAsync(IReadOnlyList<PageId> pageIds, bool transient, DateTimeOffset now, DateTimeOffset before, CancellationToken ct);

    Task<IReadOnlyList<PageReceipt>> QueueAsync(IReadOnlyList<(PageReceipt Page, NewJob Job)> pages, bool transient, CancellationToken ct);

    Task<int> QueueStrandedAsync(DateTimeOffset before, Func<PageReceipt, NewJob> job, CancellationToken ct);

    Task<bool> SaveAsync(PageUnderJob stored, CancellationToken ct);
}

public sealed record StoredPage(PageReceipt Page, bool Kept);

public sealed record PageUnderJob(PageRecord Page, JobId? JobId, BatchId? BatchId);

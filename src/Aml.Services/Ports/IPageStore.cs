using Aml.Core.PublicTextReading.Pages;
using Aml.Core.SharedKernel.Ids;

namespace Aml.Services.Ports;

/// <summary>A page is kept, or transient: held only until released, else the one-day bound (platform-contract.md#operations).
/// No operation needs a transaction: each writes in an order whose every prefix is harmless, and run again completes it
/// (a page left without its job, <see cref="QueueStrandedAsync"/> too).</summary>
public interface IPageStore
{
    Task<PageUnderJob?> GetAsync(PageId pageId, CancellationToken ct);

    /// <summary>In no order, any number of ids (500 a statement).</summary>
    Task<IReadOnlyList<PageUnderJob>> GetAllAsync(IReadOnlyList<PageId> pageIds, CancellationToken ct);

    Task<IReadOnlyList<PageReceipt>> GetReceiptsAsync(IReadOnlyList<PageId> pageIds, CancellationToken ct);

    /// <summary>The transient pages requested at or before <paramref name="before"/> removed as by <see cref="ReleaseAsync"/>;
    /// a kept submit makes the pages kept; then the receipts.</summary>
    Task<IReadOnlyList<StoredPage>> SubmittedAsync(IReadOnlyList<PageId> pageIds, bool transient, DateTimeOffset before, CancellationToken ct);

    /// <summary>Each page PENDING under its job unless already under it, then the job of each page PENDING queued unless its
    /// key is; a key held by a job under another id puts the page under that job, queued again first if it has finished. A
    /// page marked here is answered as given, any other as stored; a kept submit makes the pages kept.</summary>
    Task<IReadOnlyList<PageReceipt>> QueueAsync(IReadOnlyList<(PageReceipt Page, NewJob Job)> pages, bool transient, CancellationToken ct);

    /// <summary>Each page PENDING since at or before <paramref name="before"/> whose job id names no job: the job built for it
    /// queued under the job and batch ids the page names, or, its key held by a job under another id, the page put under that
    /// job, as by <see cref="QueueAsync"/>. Returns how many pages were repaired.</summary>
    Task<int> QueueStrandedAsync(DateTimeOffset before, Func<PageReceipt, NewJob> job, CancellationToken ct);

    /// <summary>False (nothing changed) when the page has since been queued under another job.</summary>
    Task<bool> SaveAsync(PageUnderJob stored, CancellationToken ct);

    /// <summary>A page's fetch jobs go before the page. A kept page, a page still PENDING, and a page past the bound
    /// requested again since it was found are left as they are.</summary>
    Task ReleaseAsync(IReadOnlyList<PageId> pageIds, DateTimeOffset before, CancellationToken ct);
}

public sealed record StoredPage(PageReceipt Page, bool Kept);

/// <summary>The stored page with the FETCH_PAGE job and batch it is queued under: the store's, never part of the page.</summary>
public sealed record PageUnderJob(PageRecord Page, JobId? JobId, BatchId? BatchId);

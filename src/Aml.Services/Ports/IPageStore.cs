using Aml.Core.PublicTextReading.Pages;
using Aml.Core.SharedKernel.Ids;

namespace Aml.Services.Ports;

/// <summary>A page is kept, or transient: removed at a bound counted from its latest request (platform-contract.md#operations).
/// No operation needs a transaction: each writes in an order whose every prefix is harmless, and run again completes it.</summary>
public interface IPageStore
{
    Task<PageUnderJob?> GetAsync(PageId pageId, CancellationToken ct);

    Task<IReadOnlyList<PageUnderJob>> GetAllAsync(IReadOnlyList<PageId> pageIds, CancellationToken ct);

    Task<IReadOnlyList<PageReceipt>> GetReceiptsAsync(IReadOnlyList<PageId> pageIds, CancellationToken ct);

    /// <summary>The transient pages requested at or before <paramref name="before"/> removed, a page's fetch jobs, where it has
    /// rows, before the page: never one still PENDING, nor one requested again since it was found. Then a kept submit makes the
    /// pages kept, a transient one is the latest request, at <paramref name="now"/>, of those that are transient; then the receipts.</summary>
    Task<IReadOnlyList<StoredPage>> SubmittedAsync(IReadOnlyList<PageId> pageIds, bool transient, DateTimeOffset now, DateTimeOffset before, CancellationToken ct);

    /// <summary>Each page PENDING under its job unless already under it, then its fetch queued unless it is (a job row, whose key
    /// held under another id puts the page under that job, or a task, which needs none of the job but its ids). A page marked
    /// here is answered as given, any other as stored; a kept submit makes the pages kept.</summary>
    Task<IReadOnlyList<PageReceipt>> QueueAsync(IReadOnlyList<(PageReceipt Page, NewJob Job)> pages, bool transient, CancellationToken ct);

    /// <summary>The fetch never queued of each page left so since at or before <paramref name="before"/>, queued as by
    /// <see cref="QueueAsync"/>. Returns how many were queued or put under the job holding their key.</summary>
    Task<int> QueueStrandedAsync(DateTimeOffset before, Func<PageReceipt, NewJob> job, CancellationToken ct);

    /// <summary>False (nothing changed) when the page has since been queued under another job, or, in a store that can tell, anew.</summary>
    Task<bool> SaveAsync(PageUnderJob stored, CancellationToken ct);
}

public sealed record StoredPage(PageReceipt Page, bool Kept);

/// <summary>The stored page with the FETCH_PAGE job and batch it is queued under: the store's, never part of the page.</summary>
public sealed record PageUnderJob(PageRecord Page, JobId? JobId, BatchId? BatchId);

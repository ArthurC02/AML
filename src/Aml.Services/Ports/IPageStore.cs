using Aml.Core.Pages;

namespace Aml.Services.Ports;

/// <summary>Pages received by URL, one record per page id (external-sources.md#received-url-source-2). A page is kept, or
/// transient (one the grounding search found): held only until it is released, else the one-day bound (platform-contract.md, transient pages).</summary>
public interface IPageStore
{
    Task<PageRecord?> GetAsync(string pageId, CancellationToken ct);

    /// <summary>The pages stored under the ids given, in no order, any number of them (read 500 ids a statement); an unknown id has none.</summary>
    Task<IReadOnlyList<PageRecord>> GetAllAsync(IReadOnlyList<string> pageIds, CancellationToken ct);

    /// <summary>The receipts of the pages stored under the ids given (never their text or reading), in no order, any number of
    /// them; an unknown id has none. A read only: how a wait for pages to settle looks again.</summary>
    Task<IReadOnlyList<PageReceipt>> GetReceiptsAsync(IReadOnlyList<string> pageIds, CancellationToken ct);

    /// <summary>The receipts of the pages of one submit as stored (never their text or reading), in no order (an unknown id has
    /// none), each with whether it is kept, after the transient pages requested at or before <paramref name="before"/> are
    /// removed (the one-day bound); a kept submit (<paramref name="transient"/> false) makes the pages kept. One transaction.</summary>
    Task<IReadOnlyList<StoredPage>> SubmittedAsync(IReadOnlyList<string> pageIds, bool transient, DateTimeOffset before, CancellationToken ct);

    /// <summary>
    /// Queues each page's fetch job and marks the page PENDING with that job, all in one transaction (inserting a page when it is
    /// new, transient as given). A page whose job's idempotency key is already queued is left as it is and answered as stored.
    /// Either way a kept submit makes the pages kept. The receipts in the order given.
    /// </summary>
    Task<IReadOnlyList<PageReceipt>> QueueAsync(IReadOnlyList<(PageReceipt Page, NewJob Job)> pages, bool transient, CancellationToken ct);

    /// <summary>Stores a fetch outcome; false (nothing changed) when the page has since been queued under another job.</summary>
    Task<bool> SaveAsync(PageRecord page, CancellationToken ct);

    /// <summary>Removes the transient pages of <paramref name="pageIds"/> and those requested at or before <paramref name="before"/>,
    /// with their fetch jobs; a kept page, an unknown id and a page still PENDING are left as they are.</summary>
    Task ReleaseAsync(IReadOnlyList<string> pageIds, DateTimeOffset before, CancellationToken ct);
}

/// <summary>A page's receipt as stored, and whether it is kept (false: transient).</summary>
public sealed record StoredPage(PageReceipt Page, bool Kept);

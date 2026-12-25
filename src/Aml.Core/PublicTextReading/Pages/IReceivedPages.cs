using Aml.Core.SharedKernel.Ids;

namespace Aml.Core.PublicTextReading.Pages;

/// <summary>Pages by URL: one received is held; one only a search submitted, for a bounded time (platform-contract.md#transient-bound).</summary>
public interface IPageSubmission
{
    Task<IReadOnlyList<PageReceipt>> SubmitAsync(IReadOnlyList<string> canonicalUrls, CancellationToken ct);
}

/// <summary>The source of a page, no store of the bank's, so not a storage port (platform-contract.md#operations).</summary>
public interface IReceivedPages : IPageSubmission
{
    Task<PageRecord?> GetAsync(PageId pageId, CancellationToken ct);

    /// <summary>Ids never yielded are PENDING only when the enumeration ended without an exception.</summary>
    IAsyncEnumerable<SettledPage> GetAllAsync(IReadOnlyList<PageId> pageIds, TimeSpan wait, CancellationToken ct);

    /// <summary>One getDocuments request's, as the wait is one request's.</summary>
    public const int MaxWaitedPageIds = 500;

    public static void CheckWaited(int distinctIds, TimeSpan wait)
    {
        if (wait > TimeSpan.Zero && distinctIds > MaxWaitedPageIds)
            throw new ArgumentException($"A wait is asked for at most {MaxWaitedPageIds} page ids.", nameof(distinctIds));
    }
}

/// <summary>Page null when no page has the id.</summary>
public sealed record SettledPage(PageId PageId, PageRecord? Page);

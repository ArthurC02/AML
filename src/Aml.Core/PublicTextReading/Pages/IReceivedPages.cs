using Aml.Core.SharedKernel.Ids;

namespace Aml.Core.PublicTextReading.Pages;

/// <summary>The source of a page, no store of the bank's, so not a storage port (platform-contract.md#operations).</summary>
public interface IReceivedPages
{
    /// <summary><paramref name="transient"/>: held until released or a day, unless a kept submit of the same page keeps it.</summary>
    Task<IReadOnlyList<PageReceipt>> SubmitAsync(IReadOnlyList<string> canonicalUrls, bool transient, CancellationToken ct);

    /// <summary>A page kept or still PENDING is not removed; an unknown id is no error.</summary>
    Task ReleaseAsync(IReadOnlyList<PageId> pageIds, CancellationToken ct);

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

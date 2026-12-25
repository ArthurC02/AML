using Aml.Core.SharedKernel.Ids;

namespace Aml.Core.PublicTextReading.Pages;

public interface IPageSubmission
{
    Task<IReadOnlyList<PageReceipt>> SubmitAsync(IReadOnlyList<string> canonicalUrls, CancellationToken ct);
}

public interface IReceivedPages : IPageSubmission
{
    Task<PageRecord?> GetAsync(PageId pageId, CancellationToken ct);

    IAsyncEnumerable<SettledPage> GetAllAsync(IReadOnlyList<PageId> pageIds, TimeSpan wait, CancellationToken ct);

    public const int MaxWaitedPageIds = 500;

    public static void CheckWaited(int distinctIds, TimeSpan wait)
    {
        if (wait > TimeSpan.Zero && distinctIds > MaxWaitedPageIds)
            throw new ArgumentException($"A wait is asked for at most {MaxWaitedPageIds} page ids.", nameof(distinctIds));
    }
}

public sealed record SettledPage(PageId PageId, PageRecord? Page);

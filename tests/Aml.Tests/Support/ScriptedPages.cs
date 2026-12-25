using Aml.Core.PublicTextReading.Pages;

namespace Aml.Tests;

/// <summary>Received pages in memory: an id not in <see cref="Pages"/> names no page, and a PENDING page is never yielded as settled.</summary>
public sealed class ScriptedPages : IReceivedPages
{
    public Dictionary<PageId, PageRecord> Pages { get; } = [];
    public List<TimeSpan> Waits { get; } = [];

    public Task<IReadOnlyList<PageReceipt>> SubmitAsync(IReadOnlyList<string> canonicalUrls, CancellationToken ct) =>
        Task.FromResult<IReadOnlyList<PageReceipt>>([.. canonicalUrls.Select(u => new PageReceipt(PageId.Of(u), u, PageStatus.Pending, DateTimeOffset.UnixEpoch))]);

    public Task<PageRecord?> GetAsync(PageId pageId, CancellationToken ct) => Task.FromResult(Pages.GetValueOrDefault(pageId));

    public IAsyncEnumerable<SettledPage> GetAllAsync(IReadOnlyList<PageId> pageIds, TimeSpan wait, CancellationToken ct)
    {
        Waits.Add(wait);
        return pageIds.Distinct().Where(id => Pages.GetValueOrDefault(id) is not { Status: PageStatus.Pending })
            .Select(id => new SettledPage(id, Pages.GetValueOrDefault(id))).ToAsyncEnumerable();
    }
}

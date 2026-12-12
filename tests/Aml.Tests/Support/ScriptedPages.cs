using Aml.Core.PublicTextReading.Pages;

namespace Aml.Tests;

/// <summary>Received pages in memory: an id not in <see cref="Pages"/> names no page, a PENDING page is never yielded as settled,
/// and each receipt takes the next of <see cref="Receipts"/> (PENDING once they run out).</summary>
public sealed class ScriptedPages : IReceivedPages
{
    public Dictionary<PageId, PageRecord> Pages { get; } = [];
    public List<PageStatus> Receipts { get; } = [];
    private int _receipted;
    public List<(IReadOnlyList<string> Urls, bool Transient)> Submits { get; } = [];
    public List<TimeSpan> Waits { get; } = [];
    public List<IReadOnlyList<PageId>> Releases { get; } = [];
    public Exception? ReleaseFailure { get; set; }

    public Task<IReadOnlyList<PageReceipt>> SubmitAsync(IReadOnlyList<string> canonicalUrls, bool transient, CancellationToken ct)
    {
        Submits.Add((canonicalUrls, transient));
        IReadOnlyList<PageReceipt> receipts = [.. canonicalUrls.Select(u => new PageReceipt(PageId.Of(u), u, _receipted < Receipts.Count ? Receipts[_receipted++] : PageStatus.Pending, DateTimeOffset.UnixEpoch))];
        return Task.FromResult(receipts);
    }

    public Task ReleaseAsync(IReadOnlyList<PageId> pageIds, CancellationToken ct)
    {
        Releases.Add(pageIds);
        return ReleaseFailure is null ? Task.CompletedTask : Task.FromException(ReleaseFailure);
    }

    public Task<PageRecord?> GetAsync(PageId pageId, CancellationToken ct) => Task.FromResult(Pages.GetValueOrDefault(pageId));

    public IAsyncEnumerable<SettledPage> GetAllAsync(IReadOnlyList<PageId> pageIds, TimeSpan wait, CancellationToken ct)
    {
        Waits.Add(wait);
        return pageIds.Distinct().Where(id => Pages.GetValueOrDefault(id) is not { Status: PageStatus.Pending })
            .Select(id => new SettledPage(id, Pages.GetValueOrDefault(id))).ToAsyncEnumerable();
    }
}

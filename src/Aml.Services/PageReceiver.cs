using Aml.Core.Pages;
using Aml.Services.Ports;

namespace Aml.Services;

public static class PageReceiving
{
    public static async Task<IReadOnlyList<ReceivedUrl>> ReceiveAsync(this IReceivedPages pages, IReadOnlyList<string?> urls, bool transient, CancellationToken ct)
    {
        var read = urls.Select(PageUrl.Read).ToList();
        var submitted = new Queue<PageReceipt>(await pages.SubmitAsync([.. read.Where(r => r.Canonical is not null).Select(r => r.Canonical!)], transient, ct).ConfigureAwait(false));
        return [.. read.Select(r => r.Canonical is null ? new ReceivedUrl(null, r.Broken) : new ReceivedUrl(submitted.Dequeue(), null))];
    }
}

/// <summary>Pages received by URL, in process (external-sources.md#received-url-source-2): the receipts, the stored pages
/// and their release; <see cref="PageFetcher"/> runs the fetches queued here.</summary>
public sealed class PageReceiver(IPageStore store, TimeProvider clock) : IReceivedPages
{
    /// <summary>Reuse of an outcome other than a kept page's READ, and the one-day bound of a transient page; the job key holds
    /// the date, so a page is fetched at most once a day.</summary>
    public static readonly TimeSpan MaxAge = TimeSpan.FromDays(1);

    public async Task<IReadOnlyList<PageReceipt>> SubmitAsync(IReadOnlyList<string> canonicalUrls, bool transient, CancellationToken ct)
    {
        if (canonicalUrls.Count == 0) return [];
        var now = clock.GetUtcNow();
        var pageIds = canonicalUrls.Select(PageUrl.PageId).ToList();
        var urls = canonicalUrls.Zip(pageIds).DistinctBy(u => u.Second, StringComparer.Ordinal).ToList();
        var stored = (await store.SubmittedAsync([.. urls.Select(u => u.Second)], transient, now - MaxAge, ct).ConfigureAwait(false))
            .ToDictionary(s => s.Page.PageId, StringComparer.Ordinal);
        // Keyed by page id, never by URL: a lookup that misses names no URL.
        var answers = new Dictionary<string, PageReceipt>(StringComparer.Ordinal);
        var fetches = new List<(PageReceipt, NewJob)>();
        foreach (var (url, pageId) in urls)
        {
            if (stored.TryGetValue(pageId, out var page) && Reused(page, now)) { answers[pageId] = page.Page; continue; }
            var receipt = new PageReceipt(pageId, url, PageStatus.Pending, now);
            fetches.Add((receipt, PageFetcher.Job(receipt)));
        }
        if (fetches.Count > 0)
            foreach (var page in await store.QueueAsync(fetches, transient, ct).ConfigureAwait(false)) answers[page.PageId] = page;
        return [.. pageIds.Select(id => answers[id])];
    }

    // A kept READ page is reused whatever its age: a published article rarely changes, and its reading names the versions
    // that made it (decisions.md#sources-and-list-types).
    private static bool Reused(StoredPage stored, DateTimeOffset now) =>
        stored.Page is { Status: not PageStatus.Pending, FetchedAt: { } at } page && ((stored.Kept && page.Status == PageStatus.Read) || now - at < MaxAge);

    public Task ReleaseAsync(IReadOnlyList<string> pageIds, CancellationToken ct) =>
        store.ReleaseAsync([.. pageIds.Where(PageUrl.IsPageId)], clock.GetUtcNow() - MaxAge, ct);

    public async Task<PageRecord?> GetAsync(string pageId, CancellationToken ct) => (await GetWithJobAsync(pageId, ct).ConfigureAwait(false))?.Page;

    /// <summary>With the FETCH_PAGE job it is queued under: only this host's own store knows it, the platform's client does not.</summary>
    public async Task<PageUnderJob?> GetWithJobAsync(string pageId, CancellationToken ct) =>
        PageUrl.IsPageId(pageId) ? await store.GetAsync(pageId, ct).ConfigureAwait(false) : null;

    /// <summary>Bounds the memory of a many-page read (a page's text is at most 5,242,880 characters).</summary>
    public const int PagesPerRead = 20;

    public static readonly TimeSpan SettlePoll = TimeSpan.FromSeconds(1);

    /// <summary>Nothing here starts or stops a fetch: a reader that goes away leaves every fetch to its job.</summary>
    public async IAsyncEnumerable<SettledPage> GetAllAsync(IReadOnlyList<string> pageIds, TimeSpan wait,
        [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken ct)
    {
        var ids = pageIds.Distinct(StringComparer.Ordinal).ToList();
        IReceivedPages.CheckWaited(ids.Count, wait);
        var until = clock.GetUtcNow() + wait;
        var pending = new List<string>();
        await foreach (var settled in SettledAsync(ids, pending, ct).ConfigureAwait(false)) yield return settled;
        while (pending.Count > 0 && clock.GetUtcNow() < until)
        {
            var left = until - clock.GetUtcNow();
            await Task.Delay(left < SettlePoll ? left : SettlePoll, clock, ct).ConfigureAwait(false);
            var still = (await store.GetReceiptsAsync(pending, ct).ConfigureAwait(false))
                .Where(r => r.Status == PageStatus.Pending).Select(r => r.PageId).ToHashSet(StringComparer.Ordinal);
            var moved = pending.Where(id => !still.Contains(id)).ToList();
            pending.RemoveAll(id => !still.Contains(id));
            // A page queued again between its receipt and its read is PENDING again: back to waiting.
            await foreach (var settled in SettledAsync(moved, pending, ct).ConfigureAwait(false)) yield return settled;
        }
    }

    private async IAsyncEnumerable<SettledPage> SettledAsync(List<string> ids, List<string> pending,
        [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken ct)
    {
        foreach (var chunk in ids.Chunk(PagesPerRead))
            foreach (var settled in await ReadSettledAsync(chunk, pending, ct).ConfigureAwait(false)) yield return settled;
    }

    private async Task<List<SettledPage>> ReadSettledAsync(string[] ids, List<string> pending, CancellationToken ct)
    {
        var shaped = ids.Where(PageUrl.IsPageId).ToList();
        var found = (shaped.Count == 0 ? [] : await store.GetAllAsync(shaped, ct).ConfigureAwait(false)).ToDictionary(s => s.Page.PageId, s => s.Page, StringComparer.Ordinal);
        var settled = new List<SettledPage>(ids.Length);
        foreach (var id in ids)
            if (found.GetValueOrDefault(id) is { Status: PageStatus.Pending }) pending.Add(id);
            else settled.Add(new(id, PageUrl.IsPageId(id) ? found.GetValueOrDefault(id) : null));
        return settled;
    }
}

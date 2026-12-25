using Aml.Core.PublicTextReading.Pages;
using Aml.Core.SharedKernel.Ids;
using Aml.Services.Ports;

namespace Aml.Services.PublicTextReading.Pages;

public static class PageReceiving
{
    public static async Task<IReadOnlyList<ReceivedUrl>> ReceiveAsync(this IPageSubmission pages, IReadOnlyList<string?> urls, CancellationToken ct)
    {
        var read = urls.Select(PageUrl.Read).ToList();
        var submitted = new Queue<PageReceipt>(await pages.SubmitAsync([.. read.Where(r => r.Canonical is not null).Select(r => r.Canonical!)], ct).ConfigureAwait(false));
        return [.. read.Select(r => r.Canonical is null ? new ReceivedUrl(null, r.Broken) : new ReceivedUrl(submitted.Dequeue(), null))];
    }

    /// <summary>The longest wait of the platform's getDocuments (platform-contract.md), so the setting means the same in both modes.</summary>
    public static readonly TimeSpan MaxPageWait = TimeSpan.FromSeconds(300);

    /// <summary>PageWaitSeconds at most half of Batch:Timeout, so the attempt keeps time for its re-analysis; 0 turns the wait off.</summary>
    public static void ValidateWaits(TimeSpan maxWait, TimeSpan pageWait, TimeSpan batchTimeout, string section)
    {
        if (maxWait <= TimeSpan.Zero) throw new InvalidOperationException($"{section}:MaxWaitMinutes must be above zero.");
        if (pageWait < TimeSpan.Zero || pageWait > batchTimeout / 2 || pageWait > MaxPageWait || pageWait.Ticks % TimeSpan.TicksPerSecond != 0)
            throw new InvalidOperationException($"{section}:PageWaitSeconds must be whole seconds, not negative, and at most half of Batch:Timeout and at most 300.");
    }

    /// <summary>An id missing is still PENDING; null names no page. Nothing is returned unless the read ended whole.</summary>
    public static async Task<Dictionary<PageId, PageRecord?>> SettleAsync(this IReceivedPages pages, IEnumerable<PageId> pageIds, TimeSpan wait, CancellationToken ct)
    {
        var found = new Dictionary<PageId, PageRecord?>();
        await foreach (var each in pages.GetAllAsync([.. pageIds.Distinct()], wait, ct).ConfigureAwait(false))
            found[each.PageId] = each.Page;
        return found;
    }
}

/// <summary>Pages waited for are not all settled: its message is the waiting job's error code.</summary>
public sealed class PagesPendingException : Exception
{
    public PagesPendingException(string errorCode) : base(errorCode) { }
}

/// <summary>Pages by URL, in process (external-sources.md#received-url-source-2).</summary>
public sealed class PageReceiver(IPageStore store, TimeProvider clock) : IReceivedPages
{
    /// <summary>Reuse of an outcome other than a kept page's READ; the job key holds the UTC date, so a stored page has at most
    /// one job a day.</summary>
    public static readonly TimeSpan MaxAge = TimeSpan.FromDays(1);

    /// <summary>How long after its latest request a page only searches submitted is held: a search run's longest life by its
    /// defaults and room to raise them, checked at the start (platform-contract.md#transient-bound).</summary>
    public static readonly TimeSpan TransientFor = TimeSpan.FromHours(2);

    public Task<IReadOnlyList<PageReceipt>> SubmitAsync(IReadOnlyList<string> canonicalUrls, CancellationToken ct) => SubmitAsync(canonicalUrls, transient: false, ct);

    public Task<IReadOnlyList<PageReceipt>> SubmitTransientAsync(IReadOnlyList<string> canonicalUrls, CancellationToken ct) => SubmitAsync(canonicalUrls, transient: true, ct);

    private async Task<IReadOnlyList<PageReceipt>> SubmitAsync(IReadOnlyList<string> canonicalUrls, bool transient, CancellationToken ct)
    {
        if (canonicalUrls.Count == 0) return [];
        var now = clock.GetUtcNow();
        var pageIds = canonicalUrls.Select(PageId.Of).ToList();
        var urls = canonicalUrls.Zip(pageIds).DistinctBy(u => u.Second).ToList();
        var stored = await StoredAsync(urls.Select(u => u.Second), transient, now, ct).ConfigureAwait(false);
        // Keyed by page id, never by URL: a lookup that misses names no URL.
        var answers = urls.Where(u => Reused(stored.GetValueOrDefault(u.Second), now)).ToDictionary(u => u.Second, u => stored[u.Second].Page);
        foreach (var page in await QueueAsync(urls.Where(u => !answers.ContainsKey(u.Second)).Select(u => u.First), transient, now, ct).ConfigureAwait(false))
            answers[page.PageId] = page;
        return [.. pageIds.Select(id => answers[id])];
    }

    private async Task<Dictionary<PageId, StoredPage>> StoredAsync(IEnumerable<PageId> pageIds, bool transient, DateTimeOffset now, CancellationToken ct) =>
        (await store.SubmittedAsync([.. pageIds], transient, now, now - TransientFor, ct).ConfigureAwait(false)).ToDictionary(s => s.Page.PageId);

    private async Task<IReadOnlyList<PageReceipt>> QueueAsync(IEnumerable<string> urls, bool transient, DateTimeOffset now, CancellationToken ct)
    {
        List<(PageReceipt, NewJob)> fetches = [.. urls.Select(u => new PageReceipt(PageId.Of(u), u, PageStatus.Pending, now)).Select(receipt => (receipt, PageFetcher.Job(receipt)))];
        return fetches.Count == 0 ? [] : await store.QueueAsync(fetches, transient, ct).ConfigureAwait(false);
    }

    // A kept READ page is reused whatever its age: a published article rarely changes, and its reading names the versions
    // that made it (decisions.md#sources-and-list-types).
    private static bool Reused(StoredPage? stored, DateTimeOffset now) =>
        stored is { Page: { Status: not PageStatus.Pending, FetchedAt: { } at } page } && ((stored.Kept && page.Status == PageStatus.Read) || now - at < MaxAge);

    public async Task<PageRecord?> GetAsync(PageId pageId, CancellationToken ct) => (await GetWithJobAsync(pageId, ct).ConfigureAwait(false))?.Page;

    public Task<PageUnderJob?> GetWithJobAsync(PageId pageId, CancellationToken ct) => store.GetAsync(pageId, ct);

    /// <summary>Bounds the memory of a many-page read (a page's text is at most 5,242,880 characters).</summary>
    public const int PagesPerRead = 20;

    public static readonly TimeSpan SettlePoll = TimeSpan.FromSeconds(1);

    /// <summary>Nothing here starts or stops a fetch: a reader that goes away leaves every fetch to its job.</summary>
    public async IAsyncEnumerable<SettledPage> GetAllAsync(IReadOnlyList<PageId> pageIds, TimeSpan wait,
        [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken ct)
    {
        var ids = pageIds.Distinct().ToList();
        IReceivedPages.CheckWaited(ids.Count, wait);
        var until = clock.GetUtcNow() + wait;
        var pending = new List<PageId>();
        await foreach (var settled in SettledAsync(ids, pending, ct).ConfigureAwait(false)) yield return settled;
        // A page queued again between its receipt and its read is PENDING again: back to waiting.
        var later = MovedAsync(pending, until, ct).SelectMany(moved => SettledAsync(moved, pending, ct));
        await foreach (var settled in later.ConfigureAwait(false)) yield return settled;
    }

    // Each poll's pages that left PENDING; the next poll waits until the caller has read them (and put back any queued again).
    private async IAsyncEnumerable<List<PageId>> MovedAsync(List<PageId> pending, DateTimeOffset until,
        [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken ct)
    {
        while (pending.Count > 0 && clock.GetUtcNow() < until)
            yield return await MovedOnceAsync(pending, until, ct).ConfigureAwait(false);
    }

    private async Task<List<PageId>> MovedOnceAsync(List<PageId> pending, DateTimeOffset until, CancellationToken ct)
    {
        var left = until - clock.GetUtcNow();
        await Task.Delay(left < SettlePoll ? left : SettlePoll, clock, ct).ConfigureAwait(false);
        var still = (await store.GetReceiptsAsync(pending, ct).ConfigureAwait(false))
            .Where(r => r.Status == PageStatus.Pending).Select(r => r.PageId).ToHashSet();
        var moved = pending.Where(id => !still.Contains(id)).ToList();
        pending.RemoveAll(id => !still.Contains(id));
        return moved;
    }

    private IAsyncEnumerable<SettledPage> SettledAsync(List<PageId> ids, List<PageId> pending, CancellationToken ct) =>
        ids.Chunk(PagesPerRead).ToAsyncEnumerable()
            .SelectMany<PageId[], SettledPage>(async (chunk, _) => await ReadSettledAsync(chunk, pending, ct).ConfigureAwait(false));

    private async Task<List<SettledPage>> ReadSettledAsync(PageId[] ids, List<PageId> pending, CancellationToken ct)
    {
        var found = (await store.GetAllAsync(ids, ct).ConfigureAwait(false)).ToDictionary(s => s.Page.PageId, s => s.Page);
        pending.AddRange(ids.Where(id => StillPending(found.GetValueOrDefault(id))));
        return [.. ids.Where(id => !StillPending(found.GetValueOrDefault(id))).Select(id => new SettledPage(id, found.GetValueOrDefault(id)))];
    }

    private static bool StillPending(PageRecord? page) => page is { Status: PageStatus.Pending };
}

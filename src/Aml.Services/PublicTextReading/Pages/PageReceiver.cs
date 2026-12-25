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

    public static readonly TimeSpan MaxPageWait = TimeSpan.FromSeconds(300);

    public static void ValidateWaits(TimeSpan maxWait, TimeSpan pageWait, TimeSpan batchTimeout, string section)
    {
        if (maxWait <= TimeSpan.Zero) throw new InvalidOperationException($"{section}:MaxWaitMinutes must be above zero.");
        if (pageWait < TimeSpan.Zero || pageWait > batchTimeout / 2 || pageWait > MaxPageWait || pageWait.Ticks % TimeSpan.TicksPerSecond != 0)
            throw new InvalidOperationException($"{section}:PageWaitSeconds must be whole seconds, not negative, and at most half of Batch:Timeout and at most 300.");
    }

    public static async Task<Dictionary<PageId, PageRecord?>> SettleAsync(this IReceivedPages pages, IEnumerable<PageId> pageIds, TimeSpan wait, CancellationToken ct)
    {
        var found = new Dictionary<PageId, PageRecord?>();
        await foreach (var each in pages.GetAllAsync([.. pageIds.Distinct()], wait, ct).ConfigureAwait(false))
            found[each.PageId] = each.Page;
        return found;
    }
}

public sealed class PagesPendingException : Exception
{
    public PagesPendingException(string errorCode) : base(errorCode) { }
}

public sealed class PageReceiver(IPageStore store, TimeProvider clock) : IReceivedPages
{
    public static readonly TimeSpan MaxAge = TimeSpan.FromDays(1);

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

    private static bool Reused(StoredPage? stored, DateTimeOffset now) =>
        stored is { Page: { Status: not PageStatus.Pending, FetchedAt: { } at } page } && ((stored.Kept && page.Status == PageStatus.Read) || now - at < MaxAge);

    public async Task<PageRecord?> GetAsync(PageId pageId, CancellationToken ct) => (await GetWithJobAsync(pageId, ct).ConfigureAwait(false))?.Page;

    public Task<PageUnderJob?> GetWithJobAsync(PageId pageId, CancellationToken ct) => store.GetAsync(pageId, ct);

    public const int PagesPerRead = 20;

    public static readonly TimeSpan SettlePoll = TimeSpan.FromSeconds(1);

    public async IAsyncEnumerable<SettledPage> GetAllAsync(IReadOnlyList<PageId> pageIds, TimeSpan wait,
        [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken ct)
    {
        var ids = pageIds.Distinct().ToList();
        IReceivedPages.CheckWaited(ids.Count, wait);
        var until = clock.GetUtcNow() + wait;
        var pending = new List<PageId>();
        await foreach (var settled in SettledAsync(ids, pending, ct).ConfigureAwait(false)) yield return settled;
        var later = MovedAsync(pending, until, ct).SelectMany(moved => SettledAsync(moved, pending, ct));
        await foreach (var settled in later.ConfigureAwait(false)) yield return settled;
    }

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

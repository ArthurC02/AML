using Aml.Core.PublicTextReading.Pages;
using Aml.Core.Search;
using Aml.Core.SharedKernel.Ids;
using Aml.Services.PublicTextReading.Pages;

namespace Aml.Services.Search;

/// <summary>Pinned: the kept pages the found-page gate lets into the Case.</summary>
public sealed record SettledSearch(SearchRun Run, IReadOnlyList<SearchResult> Kept, IReadOnlyDictionary<SearchResult, SearchResult> Settled,
    IReadOnlyList<PageRecord> Pinned);

/// <summary>A run's kept pages, transient until released (external-sources.md#where-the-page-lives).</summary>
public sealed class KeptPages(IReceivedPages pages, SearchOptions options, TimeProvider clock, Action<SearchId, string>? releaseFailed = null)
{
    public const string PagesPending = "SEARCH_PAGES_PENDING";

    private readonly IReadOnlyList<string> entries = options.Entries();

    public IReadOnlyList<SearchResult> Filter(IEnumerable<(int Query, IReadOnlyList<WebSearchResult> Results)> found) => SearchFilter.Filter(found, entries);

    public static bool Submitted(SearchRun run) => run.Results!.All(r => r.Outcome != SearchResultOutcome.Kept || r.PageStatus is not null);

    public async Task<IReadOnlyList<SearchResult>> SubmitAsync(IReadOnlyList<SearchResult> results, CancellationToken ct)
    {
        var submitted = new Queue<PageReceipt>(await pages.SubmitAsync(
            [.. results.Where(r => r.Outcome == SearchResultOutcome.Kept).Select(SearchFilter.Canonical)], transient: true, ct).ConfigureAwait(false));
        return [.. results.Select(r => r.Outcome == SearchResultOutcome.Kept ? r with { PageStatus = submitted.Dequeue().Status } : r)];
    }

    /// <summary>Throws <see cref="PagesPendingException"/> while a kept page is still to wait for.</summary>
    public async Task<SettledSearch> SettleAsync(SearchRun run, CancellationToken ct)
    {
        var kept = run.Results!.Where(r => r.Outcome == SearchResultOutcome.Kept).ToList();
        var waitOver = clock.GetUtcNow() >= run.SearchedAt!.Value + options.MaxWait;
        var found = await pages.SettleAsync(kept.Select(r => r.PageId!.Value), waitOver ? TimeSpan.Zero : options.PageWait, ct).ConfigureAwait(false);
        // Past the wait each is read as it stands: whether it was queued again after the search decides whether it is waited for.
        var pending = kept.Select(r => r.PageId!.Value).Where(id => !found.ContainsKey(id)).Distinct().ToList();
        if (waitOver) await ReadAsTheyStandAsync(found, pending, ct).ConfigureAwait(false);
        // A kept page gone since (released by another run, or past the one-day bound) is submitted again and waited for even past
        // MaxWait, as is any page queued again: it had settled before, and its own FETCH_PAGE job's retries bound the wait.
        var gone = kept.Where(r => found.TryGetValue(r.PageId!.Value, out var page) && page is null).ToList();
        if (gone.Count > 0)
        {
            await pages.SubmitAsync([.. gone.Select(SearchFilter.Canonical)], transient: true, ct).ConfigureAwait(false);
            throw new PagesPendingException(PagesPending);
        }
        if (!waitOver && pending.Count > 0) throw new PagesPendingException(PagesPending);
        return Settled(run, kept, [.. kept.Select(r => found[r.PageId!.Value])], waitOver);
    }

    private async Task ReadAsTheyStandAsync(Dictionary<PageId, PageRecord?> found, List<PageId> pending, CancellationToken ct)
    {
        foreach (var id in pending) found[id] = await pages.GetAsync(id, ct).ConfigureAwait(false);
    }

    private SettledSearch Settled(SearchRun run, List<SearchResult> kept, List<PageRecord?> read, bool waitOver)
    {
        var requeued = read.Select(p => p!.RequestedAt > run.SearchedAt!.Value).ToList();
        if (read.Select((p, i) => p is { Status: PageStatus.Pending } && (!waitOver || requeued[i])).Any(wait => wait)) throw new PagesPendingException(PagesPending);
        var settled = kept.Zip(read).ToDictionary(x => x.First, x => FoundPages.Settle(x.First, x.Second!, entries, waitOver));
        var pinned = kept.Zip(read).Where(x => settled[x.First].Use == PageOutcome.Pinned).Select(x => x.Second!).ToList();
        return new SettledSearch(run, kept, settled, pinned);
    }

    // A failed release never fails or retries the run: the one-day bound removes what it leaves.
    public async Task ReleaseAsync(SearchId searchId, IReadOnlyList<SearchResult> kept, CancellationToken ct)
    {
        try
        {
            await pages.ReleaseAsync([.. kept.Select(r => r.PageId!.Value)], ct).ConfigureAwait(false);
        }
#pragma warning disable CA1031 // whatever the release met, the run has ended and stays so
        catch (Exception e)
#pragma warning restore CA1031
        {
            releaseFailed?.Invoke(searchId, e.GetType().Name);
        }
    }
}

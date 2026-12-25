using Aml.Core.PublicTextReading.Pages;
using Aml.Core.Search;
using Aml.Services.PublicTextReading.Pages;

namespace Aml.Services.Search;

public sealed record SettledSearch(SearchRun Run, IReadOnlyList<PageRecord> Pinned);

/// <summary>A run's kept pages, waited for and judged by the found-page gate (external-sources.md#where-the-page-lives).</summary>
public sealed class KeptPages(IReceivedPages pages, SearchOptions options, TimeProvider clock)
{
    public const string PagesPending = "SEARCH_PAGES_PENDING";

    /// <summary>Throws <see cref="PagesPendingException"/> while a kept page is still to wait for. A page gone by now is not asked for
    /// again: only a new search, a paid query, could submit it.</summary>
    public async Task<SettledSearch> SettleAsync(SearchRun run, CancellationToken ct)
    {
        var kept = run.Results!.Where(r => r.Outcome == SearchResultOutcome.Kept).Select(r => r.PageId!.Value).ToList();
        var waitOver = clock.GetUtcNow() >= run.SearchedAt!.Value + options.MaxWait;
        var found = await pages.SettleAsync(kept, waitOver ? TimeSpan.Zero : options.PageWait, ct).ConfigureAwait(false);
        if (!waitOver && kept.Any(id => !found.ContainsKey(id))) throw new PagesPendingException(PagesPending);
        var settled = run.Results!.Select(r => r.PageId is not { } id ? r
            : found.TryGetValue(id, out var page) ? FoundPages.Settle(r, page, run.AllowedHosts!) : FoundPages.NotSettled(r)).ToList();
        return new SettledSearch(run with { Results = settled, PagesNotRead = FoundPages.NotRead(settled) }, [.. settled.Where(r => r.Use == PageOutcome.Pinned).Select(r => found[r.PageId!.Value]!)]);
    }
}

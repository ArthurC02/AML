using Aml.Core.PublicTextReading.Pages;
using Aml.Core.Search;
using Aml.Services.PublicTextReading.Pages;

namespace Aml.Services.Search;

/// <summary>The one orchestration of a Grounding Search, wherever it runs (external-sources.md#grounding-search-source-3).</summary>
public sealed class GroundingSearch(IWebSearch provider, PageReceiver pages, IReadOnlyList<string> allowedHosts, TimeProvider clock, Action<Exception>? submitFailed = null)
    : IGroundingSearch
{
    private const int SubmitAttempts = 3;
    private static readonly TimeSpan BetweenSubmits = TimeSpan.FromSeconds(1);

    /// <summary>For all of them: short beside the caller's own limit, past which the paid answer would be lost after all.</summary>
    private static readonly TimeSpan SubmitWithin = TimeSpan.FromSeconds(10);

    public string Provider => provider.Provider;

    public async Task<GroundingAnswer> SearchAsync(string query, int count, CancellationToken ct)
    {
        var answer = await provider.SearchAsync(query, count, ct).ConfigureAwait(false);
        var results = SearchFilter.Judge(answer.Results.Take(count), allowedHosts);
        List<string> kept = [.. results.Where(r => r.Outcome == SearchResultOutcome.Kept).Select(r => PageUrl.Read(r.Url).Canonical!)];
        if (!await SubmittedAsync(kept, ct).ConfigureAwait(false)) results = [.. results.Select(NotSubmitted)];
        return new GroundingAnswer(results, allowedHosts, answer.SearchSuggestions);
    }

    private static FoundResult NotSubmitted(FoundResult r) =>
        r.Outcome == SearchResultOutcome.Kept ? r with { Outcome = SearchResultOutcome.NotSubmitted, PageId = null } : r;

    private async Task<bool> SubmittedAsync(List<string> urls, CancellationToken ct)
    {
        using var deadline = new CancellationTokenSource(SubmitWithin, clock);
        using var within = CancellationTokenSource.CreateLinkedTokenSource(ct, deadline.Token);
        var submitted = await SubmittedOnceAsync(urls, TimeSpan.Zero, within.Token, ct).ConfigureAwait(false);
        for (var attempt = 1; attempt < SubmitAttempts && !submitted; attempt++)
            submitted = await SubmittedOnceAsync(urls, BetweenSubmits, within.Token, ct).ConfigureAwait(false);
        return submitted;
    }

    // Whatever failed, the answer goes on; only a caller that is gone ends it.
    private async Task<bool> SubmittedOnceAsync(List<string> urls, TimeSpan after, CancellationToken within, CancellationToken ct)
    {
        try
        {
            await Task.Delay(after, clock, within).ConfigureAwait(false);
            await pages.SubmitTransientAsync(urls, within).ConfigureAwait(false);
            return true;
        }
        catch (Exception e) when (!ct.IsCancellationRequested)
        {
            submitFailed?.Invoke(e);
            return false;
        }
    }

    /// <summary>Search:AllowedHosts, each an exact host or a leading-dot entry for every host under it; none keeps nothing.</summary>
    public static IReadOnlyList<string> Hosts(IEnumerable<string> allowedHosts) =>
        [.. allowedHosts.Select(h => PageHosts.Entry(h) ?? throw new InvalidOperationException($"Search:AllowedHosts holds '{h}', which is no host name."))];
}

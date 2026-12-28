using Aml.Core.PublicTextReading.Documents;
using Aml.Core.Search;
using Aml.Services.PublicTextReading.Documents;

namespace Aml.Services.Search;

[method: System.Diagnostics.CodeAnalysis.SuppressMessage("Design", "AML0023", Justification = "Injected: provider, page submission, allowed hosts, clock and log")]
public sealed class GroundingSearch(IWebSearch provider, DocumentReceiver documents, IReadOnlyList<string> allowedHosts, TimeProvider clock, Action<Exception>? submitFailed = null)
    : IGroundingSearch
{
    private const int SubmitAttempts = 3;
    private static readonly TimeSpan BetweenSubmits = TimeSpan.FromSeconds(1);

    private static readonly TimeSpan SubmitWithin = TimeSpan.FromSeconds(10);

    public string Provider => provider.Provider;

    public async Task<GroundingAnswer> SearchAsync(string query, int count, CancellationToken ct)
    {
        var answer = await provider.SearchAsync(query, count, ct).ConfigureAwait(false);
        var results = SearchFilter.Judge(answer.Results.Take(count), allowedHosts);
        List<string> kept = [.. results.Where(r => r.Outcome == SearchResultOutcome.Allowed).Select(r => PageUrl.Read(r.Url).Canonical!)];
        if (!await SubmittedAsync(kept, ct).ConfigureAwait(false)) results = [.. results.Select(NotSubmitted)];
        return new GroundingAnswer(results, allowedHosts, answer.SearchSuggestions);
    }

    private static FoundResult NotSubmitted(FoundResult r) =>
        r.Outcome == SearchResultOutcome.Allowed ? r with { Outcome = SearchResultOutcome.NotSubmitted, DocumentId = null } : r;

    private async Task<bool> SubmittedAsync(List<string> urls, CancellationToken ct)
    {
        using var deadline = new CancellationTokenSource(SubmitWithin, clock);
        using var within = CancellationTokenSource.CreateLinkedTokenSource(ct, deadline.Token);
        var submitted = await SubmittedOnceAsync(urls, TimeSpan.Zero, within.Token, ct).ConfigureAwait(false);
        for (var attempt = 1; attempt < SubmitAttempts && !submitted; attempt++)
            submitted = await SubmittedOnceAsync(urls, BetweenSubmits, within.Token, ct).ConfigureAwait(false);
        return submitted;
    }

    private async Task<bool> SubmittedOnceAsync(List<string> urls, TimeSpan after, CancellationToken within, CancellationToken ct)
    {
        try
        {
            await Task.Delay(after, clock, within).ConfigureAwait(false);
            await documents.SubmitTransientAsync(urls, within).ConfigureAwait(false);
            return true;
        }
        catch (Exception e) when (!ct.IsCancellationRequested)
        {
            submitFailed?.Invoke(e);
            return false;
        }
    }

    public static IReadOnlyList<string> Hosts(IEnumerable<string> allowedHosts) =>
        [.. allowedHosts.Select(h => PageHosts.Entry(h) ?? throw new InvalidOperationException($"Search:AllowedHosts holds '{h}', which is no host name."))];
}

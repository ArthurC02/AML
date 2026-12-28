using Aml.Core.PublicTextReading.Documents;
using Aml.Core.Search;
using Aml.Services.Ports;
using Aml.Services.PublicTextReading.Documents;

namespace Aml.Services.Search;

[method: System.Diagnostics.CodeAnalysis.SuppressMessage("Design", "AML0023", Justification = "Injected: provider, page store, allowed hosts, clock and log")]
public sealed class GroundingSearch(IWebSearch provider, IDocumentStore store, IReadOnlyList<string> allowedHosts, TimeProvider clock, Action<Exception>? submitFailed = null)
    : IGroundingSearch
{
    private readonly DocumentReceiver documents = new(store, clock, transient: true);

    private static readonly TimeSpan SubmitWithin = TimeSpan.FromSeconds(10);

    public string Provider => provider.Provider;

    public async Task<GroundingAnswer> SearchAsync(string query, int count, CancellationToken ct)
    {
        var answer = await provider.SearchAsync(query, count, ct).ConfigureAwait(false);
        var results = SearchFilter.Judge(answer.Results.Take(count), allowedHosts);
        List<string> kept = [.. results.Where(r => r.Outcome == SearchResultOutcome.Allowed).Select(r => PageUrl.Read(r.Url).Canonical!)];
        using var deadline = new CancellationTokenSource(SubmitWithin, clock);
        using var within = CancellationTokenSource.CreateLinkedTokenSource(ct, deadline.Token);
        ct.ThrowIfCancellationRequested();
        try
        {
            await documents.SubmitAsync(kept, within.Token).ConfigureAwait(false);
        }
        catch (Exception e) when (!ct.IsCancellationRequested)
        {
            submitFailed?.Invoke(e);
            results = [.. results.Select(NotSubmitted)];
        }
        return new GroundingAnswer(results, allowedHosts, answer.SearchSuggestions);
    }

    private static FoundResult NotSubmitted(FoundResult r) =>
        r.Outcome == SearchResultOutcome.Allowed ? r with { Outcome = SearchResultOutcome.NotSubmitted, DocumentId = null } : r;

    public static IReadOnlyList<string> Hosts(IEnumerable<string> allowedHosts) =>
        [.. allowedHosts.Select(h => PageHosts.Entry(h) ?? throw new InvalidOperationException($"Search:AllowedHosts holds '{h}', which is no host name."))];
}

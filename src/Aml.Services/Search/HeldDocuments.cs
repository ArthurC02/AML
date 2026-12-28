using Aml.Core.PublicTextReading.Documents;
using Aml.Core.Search;
using Aml.Core.SharedKernel;
using Aml.Core.SharedKernel.Ids;
using Aml.Services.Host;
using Aml.Services.PublicTextReading.Documents;

namespace Aml.Services.Search;

public sealed record SettledSearch(SearchRun Run, IReadOnlyList<DocumentRecord> Pinned);

public sealed class HeldDocuments(IPublicDocuments documents, SearchOptions options, TimeProvider clock)
{
    public const string DocumentsPending = "SEARCH_DOCUMENTS_PENDING";

    public async Task<SettledSearch> SettleAsync(SearchRun run, CancellationToken ct)
    {
        var kept = run.Results!.Where(r => r.Outcome == SearchResultOutcome.Allowed).Select(r => r.DocumentId!.Value).ToList();
        var waitOver = clock.GetUtcNow() >= run.SearchedAt!.Value + options.MaxWait;
        var found = await FoundAsync(kept, waitOver ? TimeSpan.Zero : options.DocumentWait, ct).ConfigureAwait(false);
        if (!waitOver && kept.Any(id => !found.ContainsKey(id))) throw new DocumentsPendingException(DocumentsPending);
        var settled = run.Results!.Select(r => Settled(r, found, run.AllowedHosts!)).ToList();
        return new SettledSearch(run with { Results = settled, DocumentsNotRead = FoundPages.NotRead(settled) }, [.. settled.Where(r => r.Use == DocumentOutcome.Pinned).Select(r => found[r.DocumentId!.Value]!)]);
    }

    private async Task<Dictionary<DocumentId, DocumentRecord?>> FoundAsync(IReadOnlyList<DocumentId> kept, TimeSpan wait, CancellationToken ct)
    {
        try
        {
            return await documents.SettleAsync(kept, wait, ct).ConfigureAwait(false);
        }
        catch (PlatformUnavailableException)
        {
            PlatformTelemetry.PlatformUnavailable.Add(1);
            return [];
        }
    }

    private static SearchResult Settled(SearchResult result, Dictionary<DocumentId, DocumentRecord?> found, IReadOnlyList<string> allowedHosts)
    {
        if (result.DocumentId is not { } id) return result;
        return found.TryGetValue(id, out var document) ? FoundPages.Settle(result, document, allowedHosts) : FoundPages.NotSettled(result);
    }
}

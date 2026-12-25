using System.Text.Json;
using Aml.Contracts.PublicTextReading;
using Aml.Core.PublicTextReading.Pages;
using Aml.Core.SharedKernel;
using Aml.Core.SharedKernel.Ids;
using Aml.Infra.Platform;

namespace Aml.Infra.PublicTextReading.Platform;

/// <summary>URLs submitted over HTTP: the bank's to <c>readUrls</c>, of whose answer it reads the receipts alone, and evidence-api's
/// to its own search service (platform-contract.md#three-services).</summary>
public sealed class PlatformSubmission(HttpClient http, string path, TimeSpan timeout, TimeProvider clock, Action<int?, TimeSpan>? observe = null) : IPageSubmission
{
    public const string ReadUrls = "readUrls";

    /// <summary>readUrls' own path, and the search service's.</summary>
    public const string Contract = "v1/documents", Internal = "internal/documents";

    /// <summary>All chunks within one timeout: a call of many ends PLATFORM_UNAVAILABLE at one bound, not one a chunk.</summary>
    public async Task<IReadOnlyList<PageReceipt>> SubmitAsync(IReadOnlyList<string> canonicalUrls, CancellationToken ct)
    {
        using var deadline = new CancellationTokenSource(timeout, clock);
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(ct, deadline.Token);
        try
        {
            return await EachAsync(canonicalUrls.Chunk(ReadUrlsRequest.MaxUrls), linked.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException e) when (!ct.IsCancellationRequested)
        {
            throw new PlatformUnavailableException("The platform did not answer every request of the call within the timeout.", e);
        }
    }

    private async Task<IReadOnlyList<PageReceipt>> EachAsync(IEnumerable<string[]> chunks, CancellationToken within)
    {
        var receipts = new List<PageReceipt>();
        foreach (var urls in chunks) receipts.AddRange(await ReadUrlsAsync(urls, within).ConfigureAwait(false));
        return receipts;
    }

    private async Task<IReadOnlyList<PageReceipt>> ReadUrlsAsync(string[] urls, CancellationToken within)
    {
        using var message = PlatformCall.Request(HttpMethod.Post, path, JsonSerializer.Serialize(new ReadUrlsRequest(urls), PlatformJson.Outbound));
        using var head = await PlatformCall.HeadAsync(http, message, ReadUrls, timeout, clock, observe, within).ConfigureAwait(false);
        return DocumentAnswers.Receipts(head, [.. urls.Select(PageId.Of)]);
    }
}

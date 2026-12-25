using System.Text.Json;
using Aml.Contracts.PublicTextReading;
using Aml.Core.PublicTextReading.Documents;
using Aml.Core.SharedKernel;
using Aml.Core.SharedKernel.Ids;
using Aml.Infra.Platform;

namespace Aml.Infra.PublicTextReading.Platform;

public sealed class PlatformSubmission(HttpClient http, string path, TimeSpan timeout, TimeProvider clock, Action<int?, TimeSpan>? observe = null) : IDocumentSubmission
{
    public const string ReadUrls = "readUrls";

    public const string Contract = "v1/documents", Internal = "internal/documents";

    public async Task<IReadOnlyList<DocumentReceipt>> SubmitAsync(IReadOnlyList<string> canonicalUrls, CancellationToken ct)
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

    private async Task<IReadOnlyList<DocumentReceipt>> EachAsync(IEnumerable<string[]> chunks, CancellationToken within)
    {
        var receipts = new List<DocumentReceipt>();
        foreach (var urls in chunks) receipts.AddRange(await ReadUrlsAsync(urls, within).ConfigureAwait(false));
        return receipts;
    }

    private async Task<IReadOnlyList<DocumentReceipt>> ReadUrlsAsync(string[] urls, CancellationToken within)
    {
        using var message = PlatformCall.Request(HttpMethod.Post, path, JsonSerializer.Serialize(new ReadUrlsRequest(urls), PlatformJson.Outbound));
        using var head = await PlatformCall.HeadAsync(http, message, ReadUrls, timeout, clock, observe, within).ConfigureAwait(false);
        return DocumentAnswers.Receipts(head, [.. urls.Select(DocumentId.Of)]);
    }
}

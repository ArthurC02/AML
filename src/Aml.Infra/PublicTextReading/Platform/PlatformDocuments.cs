using System.Net;
using System.Text.Json;
using Aml.Contracts.PublicTextReading;
using Aml.Core.PublicTextReading.Documents;
using Aml.Core.SharedKernel;
using Aml.Core.SharedKernel.Ids;
using Aml.Infra.Platform;

namespace Aml.Infra.PublicTextReading.Platform;

public sealed class PlatformDocuments(PlatformCall platform, Func<string, string, bool> knownCode, Action<string, int?, TimeSpan>? observe = null) : IPublicDocuments
{
    public const string GetDocument = "getDocument";
    public const string GetDocuments = "getDocuments";

    private const string LookupPath = "v1/documents/lookup";

    public Task<IReadOnlyList<DocumentReceipt>> SubmitAsync(IReadOnlyList<string> canonicalUrls, CancellationToken ct) =>
        new PlatformSubmission(platform, PlatformSubmission.Contract, Observer(PlatformSubmission.ReadUrls)).SubmitAsync(canonicalUrls, ct);

    public async Task<DocumentRecord?> GetAsync(DocumentId documentId, CancellationToken ct)
    {
        using var message = PlatformCall.Request(HttpMethod.Get, $"{PlatformSubmission.Contract}/{documentId}");
        var (status, answer) = await platform.SendAsync(message, Observer(GetDocument), ct, bodilessAnswer: HttpStatusCode.NotFound).ConfigureAwait(false);
        if (answer is null) return null;
        using var document = answer;
        if (status != HttpStatusCode.OK) throw new InvalidDataException($"The platform answered getDocument with {(int)status}; the contract answers 200 or 404.");
        if (DocumentAnswers.StatusOf(document, documentId) != DocumentStatus.Read) return DocumentAnswers.Document(document, documentId, knownCode);
        var settled = await GetAllAsync([documentId], TimeSpan.Zero, ct).FirstOrDefaultAsync(ct).ConfigureAwait(false);
        return settled is not null ? settled.Record : throw new PlatformUnavailableException("The platform queued the document again while it was read.");
    }

    public static readonly TimeSpan IdleBound = TimeSpan.FromSeconds(30);

    public async IAsyncEnumerable<SettledDocument> GetAllAsync(IReadOnlyList<DocumentId> documentIds, TimeSpan wait,
        [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken ct)
    {
        if (wait < TimeSpan.Zero || wait > TimeSpan.FromSeconds(GetDocumentsRequest.MaxWaitSeconds)) throw new ArgumentOutOfRangeException(nameof(wait));
        if (wait.Ticks % TimeSpan.TicksPerSecond != 0) throw new ArgumentException("A wait on the platform is whole seconds.", nameof(wait));
        var ids = documentIds.Distinct().ToList();
        IPublicDocuments.CheckWaited(ids.Count, wait);
        var waitSeconds = (int)wait.TotalSeconds;
        using var overall = new CancellationTokenSource(wait + platform.Timeout, platform.Clock);
        using var idle = new CancellationTokenSource(Timeout.InfiniteTimeSpan, platform.Clock);
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(ct, overall.Token, idle.Token);
        var documents = ids.Chunk(GetDocumentsRequest.MaxDocumentIds).ToAsyncEnumerable().SelectMany(chunk => RequestAsync(chunk, waitSeconds, idle, linked.Token, ct));
        await foreach (var document in documents.ConfigureAwait(false))
            yield return document;
    }

    private async IAsyncEnumerable<SettledDocument> RequestAsync(DocumentId[] chunk, int waitSeconds, CancellationTokenSource idle, CancellationToken bounded,
        [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken ct)
    {
        string[] texts = [.. chunk.Select(id => id.ToString())];
        using var message = PlatformCall.Request(HttpMethod.Post, LookupPath,
            JsonSerializer.Serialize(new GetDocumentsRequest(texts, waitSeconds == 0 ? null : waitSeconds, IncludeText: true), PlatformJson.Outbound));
        var asked = texts.ToHashSet(StringComparer.Ordinal);
        using var observation = new PlatformCall.Observation(platform.Clock, Observer(GetDocuments));
        idle.CancelAfter(IdleBound);
        using var response = await platform.SendStreamedAsync(message, GetDocumentsRequest.MediaType, observation, bounded, ct).ConfigureAwait(false);
        await foreach (var document in new DocumentStream(asked, knownCode).DocumentsAsync(response, idle, bounded, ct).ConfigureAwait(false))
            yield return document;
    }

    private Action<int?, TimeSpan>? Observer(string operation) => observe is null ? null : (status, elapsed) => observe(operation, status, elapsed);
}

using System.Net;
using System.Text.Json;
using Aml.Contracts.PublicTextReading;
using Aml.Core.PublicTextReading.Documents;
using Aml.Core.SharedKernel;
using Aml.Core.SharedKernel.Ids;
using Aml.Infra.Platform;

namespace Aml.Infra.PublicTextReading.Platform;

public sealed class PlatformDocuments(HttpClient http, TimeSpan timeout, TimeProvider clock, Func<string, string, bool> knownCode,
    Action<string, int?, TimeSpan>? observe = null) : IPublicDocuments
{
    public const string GetDocument = "getDocument";
    public const string GetDocuments = "getDocuments";

    private const string LookupPath = "v1/documents/lookup";

    public Task<IReadOnlyList<DocumentReceipt>> SubmitAsync(IReadOnlyList<string> canonicalUrls, CancellationToken ct) =>
        new PlatformSubmission(http, PlatformSubmission.Contract, timeout, clock, Observer(PlatformSubmission.ReadUrls)).SubmitAsync(canonicalUrls, ct);

    public async Task<DocumentRecord?> GetAsync(DocumentId documentId, CancellationToken ct)
    {
        using var message = PlatformCall.Request(HttpMethod.Get, $"{PlatformSubmission.Contract}/{documentId}");
        var (status, answer) = await PlatformCall.SendAsync(http, message, timeout, clock, Observer(GetDocument), ct, bodilessAnswer: HttpStatusCode.NotFound).ConfigureAwait(false);
        if (answer is null) return null;
        using var document = answer;
        if (status != HttpStatusCode.OK) throw new InvalidDataException($"The platform answered getDocument with {(int)status}; the contract answers 200 or 404.");
        if (DocumentAnswers.StatusOf(document, documentId) != DocumentStatus.Read) return DocumentAnswers.Document(document, documentId, knownCode);
        await foreach (var settled in GetAllAsync([documentId], TimeSpan.Zero, ct).ConfigureAwait(false)) return settled.Record;
        throw new PlatformUnavailableException("The platform queued the document again while it was read.");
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
        using var overall = new CancellationTokenSource(wait + timeout, clock);
        using var idle = new CancellationTokenSource(Timeout.InfiniteTimeSpan, clock);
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
        using var observation = new PlatformCall.Observation(clock, Observer(GetDocuments));
        idle.CancelAfter(IdleBound);
        using var response = await PlatformCall.SendStreamedAsync(http, message, GetDocumentsRequest.MediaType, observation, bounded, ct).ConfigureAwait(false);
        await foreach (var document in DocumentStream.DocumentsAsync(response, asked, idle, knownCode, bounded, ct).ConfigureAwait(false))
            yield return document;
    }

    private Action<int?, TimeSpan>? Observer(string operation) => observe is null ? null : (status, elapsed) => observe(operation, status, elapsed);
}

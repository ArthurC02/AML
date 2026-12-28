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

    private static readonly PlatformOperation Lookup = new(GetDocuments);

    public Task<IReadOnlyList<DocumentReceipt>> SubmitAsync(IReadOnlyList<string> canonicalUrls, CancellationToken ct) =>
        new PlatformSubmission(platform, PlatformSubmission.Contract, Observer(PlatformSubmission.ReadUrls)).SubmitAsync(canonicalUrls, ct);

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
        var documents = ids.Chunk(GetDocumentsRequest.MaxDocumentIds).ToAsyncEnumerable().SelectMany(chunk => RequestAsync(chunk, waitSeconds, overall.Token, ct));
        await foreach (var document in documents.ConfigureAwait(false))
            yield return document;
    }

    private IAsyncEnumerable<SettledDocument> RequestAsync(DocumentId[] chunk, int waitSeconds, CancellationToken overall, CancellationToken ct)
    {
        string[] ids = [.. chunk.Select(id => id.ToString())];
        var body = JsonSerializer.Serialize(new GetDocumentsRequest(ids, waitSeconds == 0 ? null : waitSeconds, IncludeText: true), PlatformJson.Outbound);
        return new AnswerLines<DocumentLine>(Lookup, new(LookupPath, body, ids), line => line.DocumentId).ReadAsync(platform, Observer(GetDocuments), overall, ct).Select(Settled);
    }

    private SettledDocument Settled(DocumentLine line)
    {
        if (line.Document is { Status: DocumentStatus.Pending }) throw new PlatformUnavailableException("The platform answered a document still PENDING as settled.");
        var documentId = DocumentId.Parse(line.DocumentId);
        return new(documentId, line.Document is { } document ? DocumentAnswers.Checked(document, documentId, knownCode) : null);
    }

    private Action<int?, TimeSpan>? Observer(string operation) => observe is null ? null : (status, elapsed) => observe(operation, status, elapsed);
}

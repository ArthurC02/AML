using Aml.Contracts.Cases;
using Aml.Core.Cases;
using Aml.Core.PublicTextReading.Documents;
using Aml.Core.SharedKernel;
using Aml.Core.SharedKernel.Ids;
using Aml.Services.PublicTextReading.Documents;

namespace Aml.Services.Cases.Intake;

public sealed record UnusableDocument(string DocumentId, string Status, string? Problem);

public sealed record DocumentsRefused(IReadOnlyList<UnusableDocument> Unusable, IReadOnlyList<string> NotReady) : IntakeRefusal;

public sealed record PinnedDocuments(IReadOnlyDictionary<string, string> Files, IReadOnlyList<UnusableDocument> Unusable, IReadOnlyList<string> NotReady)
{
    public DocumentsRefused? Refused => Unusable.Count > 0 || NotReady.Count > 0 ? new(Unusable, NotReady) : null;

    public IReadOnlyDictionary<string, string> Join(IReadOnlyDictionary<string, string> files, IEnumerable<string>? documentIds)
    {
        var documents = documentIds?.Distinct(StringComparer.Ordinal).Select(DocumentId.Parse).Select(DocumentSnapshots.FileName)
            .Select(name => KeyValuePair.Create(name, Files[name])).ToList();
        return documents is not { Count: > 0 } ? files : files.Concat(documents).ToDictionary(f => f.Key, f => f.Value);
    }
}

public static class DocumentPinning
{
    private sealed record Pin(string? FileName = null, string? File = null, UnusableDocument? Unusable = null, string? NotReady = null);

    public static async Task<PinnedDocuments> PinAsync(this IPublicDocuments documents, IEnumerable<string> documentIds, CancellationToken ct)
    {
        var asked = documentIds.Select(text => text ?? "").Distinct(StringComparer.Ordinal).Select(text => (Text: text, Id: DocumentId.TryParse(text, out var id) ? id : (DocumentId?)null)).ToList();
        var read = await documents.SettleAsync(asked.Select(a => a.Id).OfType<DocumentId>(), TimeSpan.Zero, ct).ConfigureAwait(false);
        var pins = asked.Select(a => Of(a.Text, a.Id, read)).ToList();
        return new(pins.Where(p => p.FileName is not null).ToDictionary(p => p.FileName!, p => p.File!, StringComparer.Ordinal),
            [.. pins.Select(p => p.Unusable).OfType<UnusableDocument>()], [.. pins.Select(p => p.NotReady).OfType<string>()]);
    }

    private static Pin Of(string text, DocumentId? id, Dictionary<DocumentId, DocumentRecord?> read)
    {
        if (id is not { } documentId) return new(Unusable: new(text, ProblemCodes.NotFound, null));
        if (!read.TryGetValue(documentId, out var document)) return new(NotReady: text);
        if (document is null) return new(Unusable: new(text, ProblemCodes.NotFound, null));
        return document.Status == DocumentStatus.Read ? new(DocumentSnapshots.FileName(documentId), DocumentSnapshots.Write(document))
            : new(Unusable: new(text, EnumCodes.Code(document.Status), document.Problem));
    }
}

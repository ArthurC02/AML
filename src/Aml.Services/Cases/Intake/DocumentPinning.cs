using Aml.Contracts.Cases;
using Aml.Core.Cases;
using Aml.Core.PublicTextReading.Documents;
using Aml.Core.SharedKernel;
using Aml.Core.SharedKernel.Ids;
using Aml.Services.Host;
using Aml.Services.PublicTextReading.Documents;

namespace Aml.Services.Cases.Intake;

public sealed record UnusableDocument(string DocumentId, string Status, string? Problem);

public sealed record DocumentsRefused(IReadOnlyList<UnusableDocument> Unusable, IReadOnlyList<string> NotReady);

public static class DocumentPinning
{
    public static async Task<(IReadOnlyDictionary<string, string>? Files, DocumentsRefused? Refused)> PinAsync(this IPublicDocuments documents, IEnumerable<string> documentIds, CancellationToken ct)
    {
        var asked = documentIds.Select(text => text ?? "").Distinct(StringComparer.Ordinal).Select(text => (Text: text, Id: DocumentId.TryParse(text, out var id) ? id : (DocumentId?)null)).ToList();
        if (asked.Count == 0) return (new Dictionary<string, string>(), null);
        Dictionary<DocumentId, DocumentRecord?> read = [];
        try
        {
            read = await documents.SettleAsync(asked.Select(a => a.Id).OfType<DocumentId>(), TimeSpan.Zero, ct).ConfigureAwait(false);
        }
        catch (PlatformUnavailableException)
        {
            PlatformTelemetry.PlatformUnavailable.Add(1);
            asked.RemoveAll(a => a.Id is not null);
        }
        var pending = asked.Where(a => a.Id is { } id && !read.ContainsKey(id)).ToList();
        var settled = asked.Except(pending).Select(a => (a.Text, Document: a.Id is { } id ? read[id] : null)).ToLookup(s => s.Document is { Status: DocumentStatus.Read });
        var unusable = settled[false].Select(s => new UnusableDocument(s.Text, s.Document is { } unread ? EnumCodes.Code(unread.Status) : ProblemCodes.NotFound, s.Document?.Problem)).ToList();
        if (unusable.Count + pending.Count > 0) return (null, new(unusable, [.. pending.Select(a => a.Text)]));
        return (settled[true].ToDictionary(s => DocumentSnapshots.FileName(s.Document!.DocumentId), s => DocumentSnapshots.Write(s.Document!), StringComparer.Ordinal), null);
    }
}

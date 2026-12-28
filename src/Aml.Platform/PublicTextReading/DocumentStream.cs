using Aml.Contracts.PublicTextReading;
using Aml.Core.PublicTextReading.Documents;
using Aml.Core.SharedKernel.Ids;

namespace Aml.Platform.PublicTextReading;

internal static class DocumentStream
{
    public static AnswerStream<DocumentLine> Under(object head, IReadOnlyList<DocumentId> documentIds, IAsyncEnumerable<SettledDocument> documents) =>
        new([.. documentIds.Select(id => id.ToString())], documents.Select(Line), line => line.DocumentId) { Head = head };

    public static AnswerStream<DocumentLine> Of(IReadOnlyList<string> documentIds, IAsyncEnumerable<SettledDocument> documents)
    {
        var none = documentIds.Distinct(StringComparer.Ordinal).Where(id => !DocumentId.TryParse(id, out _)).Select(id => new DocumentLine(id, null));
        return new(documentIds, none.ToAsyncEnumerable().Concat(documents.Select(Line)), line => line.DocumentId);
    }

    private static DocumentLine Line(SettledDocument settled) => new(settled.DocumentId.ToString(), settled.Record);

    public static IAsyncEnumerable<SettledDocument> Shown(IAsyncEnumerable<SettledDocument> documents, bool? includeText) =>
        includeText == true ? documents : documents.Select(settled => settled with { Record = Evidence(settled.Record) });

    public static DocumentRecord? Evidence(DocumentRecord? document) => document is null ? null : document with { Text = null };
}

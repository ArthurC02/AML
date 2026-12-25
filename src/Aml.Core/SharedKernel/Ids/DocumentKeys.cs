namespace Aml.Core.SharedKernel.Ids;

public enum DocumentSource { WebPage, Judgment }

public static class DocumentKeys
{
    internal const string Web = "WEB:";
    internal const string Court = "JY:";

    public static string Of(DocumentId documentId, JudgmentId? judgmentId) => judgmentId is null ? Web + documentId : Court + judgmentId;

    public static DocumentId IdOf(JudgmentId judgmentId) => DocumentId.Of(Court + judgmentId);

    public static bool TryRead(string? key, out DocumentSource source, out DocumentId documentId)
    {
        source = key?.StartsWith(Court, StringComparison.Ordinal) == true ? DocumentSource.Judgment : DocumentSource.WebPage;
        if (source == DocumentSource.WebPage) return DocumentId.TryParse(key?.StartsWith(Web, StringComparison.Ordinal) == true ? key[Web.Length..] : null, out documentId);
        documentId = JudgmentId.TryParse(key![Court.Length..], out var judgment) ? IdOf(judgment!) : default;
        return judgment is not null;
    }
}

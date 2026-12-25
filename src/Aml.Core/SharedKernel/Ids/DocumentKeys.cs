namespace Aml.Core.SharedKernel.Ids;

public enum DocumentSource { WebPage, Judgment }

public static class DocumentKeys
{
    internal const string Web = "WEB:";
    internal const string Court = "JY:";

    public static string Of(PageId pageId, JudgmentId? judgmentId) => judgmentId is null ? Web + pageId : Court + judgmentId;

    public static PageId PageOf(JudgmentId judgmentId) => PageId.Of(Court + judgmentId);

    public static bool TryRead(string? key, out DocumentSource source, out PageId pageId)
    {
        source = key?.StartsWith(Court, StringComparison.Ordinal) == true ? DocumentSource.Judgment : DocumentSource.WebPage;
        if (source == DocumentSource.WebPage) return PageId.TryParse(key?.StartsWith(Web, StringComparison.Ordinal) == true ? key[Web.Length..] : null, out pageId);
        pageId = JudgmentId.TryParse(key![Court.Length..], out var judgment) ? PageOf(judgment!) : default;
        return judgment is not null;
    }
}

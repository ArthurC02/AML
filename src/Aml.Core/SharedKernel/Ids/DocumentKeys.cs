namespace Aml.Core.SharedKernel.Ids;

public enum DocumentSource { WebPage, Judgment }

/// <summary>A public document's key: its source's namespace, then the page id or the court's id (platform-contract.md#document-keys).</summary>
public static class DocumentKeys
{
    internal const string Web = "WEB:";
    internal const string Court = "JY:";

    public static string Of(PageId pageId, JudgmentId? judgmentId) => judgmentId is null ? Web + pageId : Court + judgmentId;

    /// <summary>The id a judgment is held under.</summary>
    public static PageId PageOf(JudgmentId judgmentId) => PageId.Of(Court + judgmentId);

    /// <summary>False for text that is no such key.</summary>
    public static bool TryRead(string? key, out DocumentSource source, out PageId pageId)
    {
        source = key?.StartsWith(Court, StringComparison.Ordinal) == true ? DocumentSource.Judgment : DocumentSource.WebPage;
        if (source == DocumentSource.WebPage) return PageId.TryParse(key?.StartsWith(Web, StringComparison.Ordinal) == true ? key[Web.Length..] : null, out pageId);
        pageId = JudgmentId.TryParse(key![Court.Length..], out var judgment) ? PageOf(judgment!) : default;
        return judgment is not null;
    }
}

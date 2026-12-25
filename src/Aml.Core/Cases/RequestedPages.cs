using System.ComponentModel;
using Aml.Core.PartiesAndLists.Retrieval;
using Aml.Core.PublicTextReading.Pages;
using Aml.Core.Search;
using Aml.Core.SharedKernel.Ids;

namespace Aml.Core.Cases;

public sealed record RequestedPage(
    [property: Description("網頁編號（正規化網址的 SHA-256）")] PageId PageId,
    [property: Description("網頁狀態：READ、REFUSED、FAILED、PENDING；沒有此編號的網頁時省略")] PageStatus? Status,
    [property: Description("網頁對案件的用途：PINNED 固定為案件輸入（網頁_<pageId>.json）並比對；PAGE_NOT_READ 網頁 REFUSED、FAILED 或不存在；PAGE_NOT_SETTLED 等待時限（CasePages:MaxWaitMinutes）到時仍未讀完；仍在讀取時省略（PIN_CASE_PAGES 工作讀完後寫入新的 revision）")] PageOutcome? Use = null);

/// <summary>Kept with the input files: a re-analysis names the same pages as they stood (external-sources.md#received-url-source-2).</summary>
public static class RequestedPages
{
    public const string FileName = "網頁網址.json";

    public static bool IsFile(string name) => string.Equals(ProfileFileNames.LastSegment(name), FileName, StringComparison.OrdinalIgnoreCase);

    public static RequestedPage Of(PageId pageId, bool settled, PageRecord? page, bool waitOver) =>
        !settled ? new(pageId, PageStatus.Pending, waitOver ? PageOutcome.PageNotSettled : null)
        : new(pageId, page?.Status, page is { Status: PageStatus.Read } ? PageOutcome.Pinned : PageOutcome.PageNotRead);

    public static IReadOnlyList<PageId> Pending(IReadOnlyList<RequestedPage> pages) => [.. pages.Where(p => p.Use is null).Select(p => p.PageId)];

    /// <summary>A page still being read counts too.</summary>
    public static int NotRead(IReadOnlyList<RequestedPage>? pages) => (pages ?? []).Count(p => p.Use != PageOutcome.Pinned);

    /// <summary>A settled page replaces its entry in place; a page not there is added at the end.</summary>
    public static IReadOnlyList<RequestedPage> Merge(IReadOnlyList<RequestedPage>? current, IReadOnlyList<RequestedPage> settled)
    {
        var byId = settled.ToDictionary(p => p.PageId);
        var kept = (current ?? []).Select(p => byId.GetValueOrDefault(p.PageId) ?? p).ToList();
        var known = kept.Select(p => p.PageId).ToHashSet();
        return [.. kept, .. settled.Where(p => !known.Contains(p.PageId))];
    }
}

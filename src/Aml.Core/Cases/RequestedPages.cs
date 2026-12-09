using System.ComponentModel;
using System.Text.Json;
using Aml.Core.Pages;
using Aml.Core.Retrieval;

namespace Aml.Core.Cases;

/// <summary>One URL a Case was given (pageUrls), by its page id, as it stood for the revision.</summary>
public sealed record RequestedPage(
    [property: Description("網頁編號（正規化網址的 SHA-256）")] string PageId,
    [property: Description("網頁狀態：READ、REFUSED、FAILED、PENDING；沒有此編號的網頁時省略")] PageStatus? Status,
    [property: Description("網頁對案件的用途：PINNED 固定為案件輸入（網頁_<pageId>.json）並比對；PAGE_NOT_READ 網頁 REFUSED、FAILED 或不存在；PAGE_NOT_SETTLED 等待時限（CasePages:MaxWaitMinutes）到時仍未讀完；仍在讀取時省略（PIN_CASE_PAGES 工作讀完後寫入新的 revision）")] PageOutcome? Use = null);

/// <summary>
/// The URLs a Case was given (pageUrls, external-sources.md#received-url-source-2), kept with its input files as the list
/// search is (<see cref="ListSearch"/>): one file, 網頁網址.json, each page's id, status and use in the order given. A page READ
/// is pinned as a received page (<see cref="PageSnapshots.FileName"/>); a page still being read has no use until the Case's
/// PIN_CASE_PAGES job settles it. A re-analysis of the stored input names the same pages as they stood.
/// </summary>
public static class RequestedPages
{
    public const string FileName = "網頁網址.json";

    public static bool IsFile(string name) => string.Equals(ProfileFileNames.LastSegment(name), FileName, StringComparison.OrdinalIgnoreCase);

    /// <summary>The page as read: <paramref name="settled"/> false while it is still PENDING, which has no use while it may still
    /// be waited for (<paramref name="waitOver"/> false) and is PAGE_NOT_SETTLED once it may not; a page READ is PINNED; one
    /// REFUSED or FAILED, or no page (null), is PAGE_NOT_READ.</summary>
    public static RequestedPage Of(string pageId, bool settled, PageRecord? page, bool waitOver) =>
        !settled ? new(pageId, PageStatus.Pending, waitOver ? PageOutcome.PageNotSettled : null)
        : new(pageId, page?.Status, page is { Status: PageStatus.Read } ? PageOutcome.Pinned : PageOutcome.PageNotRead);

    /// <summary>The ids of the pages still being read (no use yet).</summary>
    public static IReadOnlyList<string> Pending(IReadOnlyList<RequestedPage> pages) => [.. pages.Where(p => p.Use is null).Select(p => p.PageId)];

    /// <summary>The pages of <paramref name="current"/> in their order, each of <paramref name="settled"/> in place of the entry
    /// of its page; a page not there is added at the end.</summary>
    public static IReadOnlyList<RequestedPage> Merge(IReadOnlyList<RequestedPage>? current, IReadOnlyList<RequestedPage> settled)
    {
        var byId = settled.ToDictionary(p => p.PageId, StringComparer.Ordinal);
        var kept = (current ?? []).Select(p => byId.GetValueOrDefault(p.PageId) ?? p).ToList();
        var known = kept.Select(p => p.PageId).ToHashSet(StringComparer.Ordinal);
        return [.. kept, .. settled.Where(p => !known.Contains(p.PageId))];
    }

    public static string Write(IReadOnlyList<RequestedPage> pages) => JsonSerializer.Serialize(pages, CaseJson.Options);

    public static IReadOnlyList<RequestedPage> Read(string json) =>
        JsonSerializer.Deserialize<List<RequestedPage>>(json, CaseJson.Options) is { } pages && pages.All(p => p?.PageId is not null)
            ? pages : throw new JsonException("Not the pages of a Case's URLs");

    /// <summary>The pages a Case's input files hold (<see cref="FileName"/>), or none.</summary>
    public static IReadOnlyList<RequestedPage> In(IReadOnlyDictionary<string, string> files) =>
        files.FirstOrDefault(f => IsFile(f.Key)).Value is { } json ? Read(json) : [];
}

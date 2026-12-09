using Aml.Hosting;
using Aml.Infra.Txt;
using Aml.Services;
using Microsoft.AspNetCore.Http.HttpResults;

namespace Aml.Api.Endpoints;

/// <summary>RFC 9457 problem responses (the shared part in <see cref="ProblemResponses"/>); every problem has a detail, errors[] (what is wrong where) and fix (what to send instead).</summary>
internal static class Problems
{
    public const string InvalidRequest = ProblemResponses.InvalidRequest;
    public const string UnsupportedFile = "UNSUPPORTED_FILE";
    public const string InputIncomplete = "INPUT_INCOMPLETE";
    public const string InputUnreadable = "INPUT_UNREADABLE";
    public const string PageNotReady = "PAGE_NOT_READY";
    public const string PageUnusable = "PAGE_UNUSABLE";
    public const string ListChangingCode = "LIST_CHANGING";
    public const string PlatformUnavailableCode = "PLATFORM_UNAVAILABLE";

    /// <summary>LIST_CHANGING (503, Retry-After set by the caller): the list database changed on every read of the list search.</summary>
    public static ProblemHttpResult ListChanging() =>
        Of(StatusCodes.Status503ServiceUnavailable, ListChangingCode, "The list database is being imported and changed on every read of the list search.",
            "Send the same request again after the seconds in Retry-After; the request need not change.", new { problem = ListChangingCode });

    /// <summary>PLATFORM_UNAVAILABLE (503): the public-data platform, which reads the attached news and keeps the received pages, could not be reached in time.</summary>
    public static ProblemHttpResult PlatformUnavailable() =>
        Of(StatusCodes.Status503ServiceUnavailable, PlatformUnavailableCode,
            "The public-data platform that reads the attached news and keeps the received pages could not be reached or did not answer in time; this host analysed and queued nothing.",
            "Send the same request again later; the request need not change.", new { problem = PlatformUnavailableCode });

    public static ProblemHttpResult Of(string code, string detail, string fix, params object[] errors) => ProblemResponses.Of(code, detail, fix, errors);

    public static ProblemHttpResult Of(int status, string code, string detail, string fix, params object[] errors) =>
        ProblemResponses.Of(status, code, detail, fix, errors);

    /// <summary>PAGE_UNUSABLE (400) when a named page is unknown, REFUSED or FAILED; else PAGE_NOT_READY (409) when one is PENDING; null when every page is READ.</summary>
    public static ProblemHttpResult? Pages(Aml.Services.PinnedPages pinned) =>
        pinned.Unusable.Count > 0
            ? Of(PageUnusable, "Some named pages cannot be used.", "Name only pages that GET /api/pages/{pageId} returns READ; a REFUSED or FAILED page can be sent to POST /api/pages again on a later day.",
                [.. pinned.Unusable.Select(p => (object)new { parameter = "pageIds", pageId = p.PageId, status = p.Status, problem = p.Problem })])
        : pinned.NotReady.Count > 0
            ? Of(StatusCodes.Status409Conflict, PageNotReady, "Some named pages are still being fetched.", "Wait until GET /api/pages/{pageId} returns READ, then send the request again.",
                [.. pinned.NotReady.Select(id => (object)new { parameter = "pageIds", pageId = id, status = "PENDING" })])
        : null;

    private static readonly string PageUrlsFix = $"Send pageUrls with at most {Core.Pages.PageUrls.Max} URLs, each an absolute http or https URL, without a user name or password, "
        + $"on port 80 or 443, of at most {Core.Pages.PageUrl.MaxLength} characters.";

    /// <summary>The errors[] of a Case's pageUrls not taken (<paramref name="item"/>: the batch item's index): COUNT, or each
    /// URL by its index and rule, never the URL; empty when taken.</summary>
    public static IEnumerable<object> PageUrlErrors(Core.Pages.PageUrls urls, int? item = null) => urls.TooMany
        ? [Item(new { parameter = "pageUrls", problem = "COUNT" }, item)]
        : urls.Broken.Select(b => Item(new { parameter = "pageUrls", index = b.Index, rule = b.Rule }, item));

    public static ProblemHttpResult PageUrlsRefused(IEnumerable<object> errors) =>
        Of(InvalidRequest, $"Some page URLs cannot be taken: at most {Core.Pages.PageUrls.Max}, each fetchable.", PageUrlsFix, [.. errors]);

    private static object Item(object error, int? item) => item is { } i ? new { item = i, error } : error;

    public static ProblemHttpResult? Top(int? top) => top is < 1 or > ProfilesEndpoints.MaxTop
        ? Of(InvalidRequest, $"top must be 1 to {ProfilesEndpoints.MaxTop}.", $"Send a top from 1 to {ProfilesEndpoints.MaxTop}, or leave it out for {ProfilesEndpoints.DefaultTop}.", new { parameter = "top" })
        : null;

    public static ProblemHttpResult? Paging(int? pageSize, string? pageToken, out int size, out (DateTimeOffset, string)? after)
    {
        size = pageSize ?? PageToken.DefaultSize;
        after = null;
        if (size is < 1 or > PageToken.MaxSize)
            return Of(InvalidRequest, $"pageSize must be 1 to {PageToken.MaxSize}.", $"Send a pageSize from 1 to {PageToken.MaxSize}, or leave it out for {PageToken.DefaultSize}.", new { parameter = "pageSize" });
        if (string.IsNullOrEmpty(pageToken)) return null;
        if (!PageToken.TryDecode(pageToken, out var key))
            return Of(InvalidRequest, "pageToken was not issued by this API.", "Send the nextPageToken of the previous page unchanged, or leave it out for the first page.", new { parameter = "pageToken" });
        after = key;
        return null;
    }

    public static ProblemHttpResult Input(CaseInputException e) => e.Problem switch
    {
        CaseInputException.Missing => Of(InputIncomplete, e.Message,
            $"Upload {e.File}: every Case needs exactly one 案件資訊*.txt and the subject's own file (客戶-背景資料.txt or 客戶-關聯人背景資料.txt).", Error(e)),
        CaseInputException.Duplicate => Of(InputIncomplete, e.Message,
            $"Send exactly one file that reads as {e.File}; remove the others.", Error(e)),
        TxtCaseReader.ProfileIdMismatch => Of(InputUnreadable, e.Message,
            $"Send {e.File} under the name of the Profile_ID its body declares, or the file of the Profile its name gives.", Error(e)),
        TxtCaseReader.NotInCaseTable => Of(InputUnreadable, e.Message,
            $"Remove {e.File}: with searchList only the Profiles of the candidate table take files from the request; a Profile the search finds is read from the list database.", Error(e)),
        _ => Of(InputUnreadable, e.Message, $"Send {e.File} as exported, in the .txt layout or as the HTML page.", Error(e)),
    };

    private static object Error(CaseInputException e) => new { file = e.File, table = e.Table, problem = e.Problem };
}

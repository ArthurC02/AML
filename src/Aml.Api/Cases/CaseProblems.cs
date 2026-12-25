using Aml.Infra.Cases.Txt;
using Aml.Services.Ports;
using Microsoft.AspNetCore.Http.HttpResults;
using static Aml.Api.Host.Problems;

namespace Aml.Api.Cases;

internal static class CaseProblems
{
    public const string InputIncomplete = "INPUT_INCOMPLETE";
    public const string InputUnreadable = "INPUT_UNREADABLE";
    public const string PageNotReady = "PAGE_NOT_READY";
    public const string PageUnusable = "PAGE_UNUSABLE";
    public const string RevisionConflictCode = "REVISION_CONFLICT";

    public static ProblemHttpResult RevisionConflict() =>
        Of(StatusCodes.Status409Conflict, RevisionConflictCode, "Other analyses of this Case took the revision number at every attempt; this analysis was not written.",
            "Send the same request again; the request need not change.", new { problem = RevisionConflictCode });

    /// <param name="upload">The problem the upload's own reading gave, for <see cref="Aml.Services.Cases.Intake.UploadRefused"/>.</param>
    public static ProblemHttpResult Refused(Aml.Services.Cases.Intake.IntakeRefusal refusal, ProblemHttpResult? upload) => refusal switch
    {
        Aml.Services.Cases.Intake.PagesRefused pages => Pages(pages),
        Aml.Services.Cases.Intake.UploadRefused => upload ?? throw new InvalidOperationException("An upload refused without the problem its reading gave."),
        _ => throw new InvalidOperationException($"No problem for the refusal {refusal.GetType().Name}."),
    };

    public static ProblemHttpResult Pages(Aml.Services.Cases.Intake.PagesRefused refused) =>
        refused.Unusable.Count > 0
            ? Of(PageUnusable, "Some named pages cannot be used.", "Name only pages that GET /api/v1/pages/{pageId} returns READ; a REFUSED or FAILED page can be sent to POST /api/v1/pages again on a later day.",
                [.. refused.Unusable.Select(p => (object)new { parameter = "pageIds", pageId = p.PageId, status = p.Status, problem = p.Problem })])
            : Of(StatusCodes.Status409Conflict, PageNotReady, "Some named pages are still being fetched.", "Wait until GET /api/v1/pages/{pageId} returns READ, then send the request again.",
                [.. refused.NotReady.Select(id => (object)new { parameter = "pageIds", pageId = id, status = "PENDING" })]);

    private static readonly string PageUrlsFix = $"Send pageUrls with at most {Core.Cases.PageUrls.Max} URLs, each an absolute http or https URL, without a user name or password, "
        + $"on port 80 or 443, of at most {Core.PublicTextReading.Pages.PageUrl.MaxLength} characters.";

    /// <summary>Each URL by its index and rule, never the URL.</summary>
    public static IEnumerable<object> PageUrlErrors(Core.Cases.PageUrls urls, int? item = null) => urls.TooMany
        ? [Item(new { parameter = "pageUrls", problem = "COUNT" }, item)]
        : urls.Broken.Select(b => Item(new { parameter = "pageUrls", index = b.Index, rule = b.Rule }, item));

    public static ProblemHttpResult PageUrlsRefused(IEnumerable<object> errors) =>
        Of(InvalidRequest, $"Some page URLs cannot be taken: at most {Core.Cases.PageUrls.Max}, each fetchable.", PageUrlsFix, [.. errors]);

    private static object Item(object error, int? item) => item is { } i ? new { item = i, error } : error;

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

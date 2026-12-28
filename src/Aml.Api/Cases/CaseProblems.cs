using Aml.Hosting.Host;
using Aml.Infra.Cases.Txt;
using Aml.Services.Ports;
using Microsoft.AspNetCore.Http.HttpResults;

namespace Aml.Api.Cases;

internal static class CaseProblems
{
    public const string InputIncomplete = "INPUT_INCOMPLETE";
    public const string InputUnreadable = "INPUT_UNREADABLE";
    public const string DocumentNotReady = "DOCUMENT_NOT_READY";
    public const string DocumentUnusable = "DOCUMENT_UNUSABLE";
    public const string RevisionConflictCode = "REVISION_CONFLICT";

    public static ProblemHttpResult RevisionConflict() =>
        new CodedProblem(StatusCodes.Status409Conflict, RevisionConflictCode, "Other analyses of this Case took the revision number at every attempt; this analysis was not written.",
            "Send the same request again; the request need not change.").With(new { problem = RevisionConflictCode });

    public static ProblemHttpResult Refused(Aml.Services.Cases.Intake.IntakeRefusal refusal, ProblemHttpResult? upload) => refusal switch
    {
        Aml.Services.Cases.Intake.DocumentsRefused documents => Documents(documents),
        Aml.Services.Cases.Intake.UploadRefused => upload ?? throw new InvalidOperationException("An upload refused without the problem its reading gave."),
        _ => throw new InvalidOperationException($"No problem for the refusal {refusal.GetType().Name}."),
    };

    public static ProblemHttpResult Documents(Aml.Services.Cases.Intake.DocumentsRefused refused) =>
        refused.Unusable.Count > 0
            ? new CodedProblem(StatusCodes.Status400BadRequest, DocumentUnusable, "Some named documents cannot be used.", "Name only documents that GET /api/v1/documents/{documentId} returns READ; a REFUSED or FAILED one can be sent to POST /api/v1/documents again on a later day.")
                .With([.. refused.Unusable.Select(p => (object)new { parameter = "documentIds", documentId = p.DocumentId, status = p.Status, problem = p.Problem })])
            : new CodedProblem(StatusCodes.Status409Conflict, DocumentNotReady, "Some named documents are still being fetched.", "Wait until GET /api/v1/documents/{documentId} returns READ, then send the request again.")
                .With([.. refused.NotReady.Select(id => (object)new { parameter = "documentIds", documentId = id, status = "PENDING" })]);

    private static readonly string PageUrlsFix = $"Send pageUrls with at most {Core.Cases.PageUrls.Max} URLs, each an absolute http or https URL, without a user name or password, "
        + $"on port 80 or 443, of at most {Core.PublicTextReading.Documents.PageUrl.MaxLength} characters.";

    public static IEnumerable<object> PageUrlErrors(Core.Cases.PageUrls urls, int? item = null) => urls.TooMany
        ? [Item(new { parameter = "pageUrls", problem = "COUNT" }, item)]
        : urls.Broken.Select(b => Item(new { parameter = "pageUrls", index = b.Index, rule = b.Rule }, item));

    public static ProblemHttpResult PageUrlsRefused(IEnumerable<object> errors) =>
        ProblemResponses.Invalid($"Some page URLs cannot be taken: at most {Core.Cases.PageUrls.Max}, each fetchable.", PageUrlsFix, [.. errors]);

    private static object Item(object error, int? item) => item is { } i ? new { item = i, error } : error;

    public static ProblemHttpResult Input(CaseInputException e) =>
        new CodedProblem(StatusCodes.Status400BadRequest, e.Problem is CaseInputException.Missing or CaseInputException.Duplicate ? InputIncomplete : InputUnreadable, e.Message, InputFix(e))
            .With(new { file = e.File, table = e.Table, problem = e.Problem });

    private static string InputFix(CaseInputException e) => e.Problem switch
    {
        CaseInputException.Missing => $"Upload {e.File}: every Case needs exactly one 案件資訊*.txt and the subject's own file (客戶-背景資料.txt or 客戶-關聯人背景資料.txt).",
        CaseInputException.Duplicate => $"Send exactly one file that reads as {e.File}; remove the others.",
        TxtCaseReader.ProfileIdMismatch => $"Send {e.File} under the name of the Profile_ID its body declares, or the file of the Profile its name gives.",
        TxtCaseReader.NotInCaseTable => $"Remove {e.File}: with searchList only the Profiles of the candidate table take files from the request; a Profile the search finds is read from the list database.",
        _ => $"Send {e.File} as exported, in the .txt layout or as the HTML page.",
    };
}

using Aml.Hosting.Host;
using Aml.Infra.Cases.Txt;
using Aml.Services.Ports;
using Microsoft.AspNetCore.Http.HttpResults;

namespace Aml.Api.Cases;

internal static class CaseProblems
{
    public const string InputIncomplete = "INPUT_INCOMPLETE";
    public const string InputUnreadable = "INPUT_UNREADABLE";

    private static readonly string PageUrlsFix = $"Send pageUrls with at most {Core.Cases.PageUrls.Max} URLs, each an absolute http or https URL, without a user name or password, "
        + $"on port 80 or 443, of at most {Core.PublicTextReading.Documents.PageUrl.MaxLength} characters.";

    public static ProblemHttpResult PageUrlsRefused(Core.Cases.PageUrls urls) =>
        ProblemResponses.Invalid($"Some page URLs cannot be taken: at most {Core.Cases.PageUrls.Max}, each fetchable.", PageUrlsFix,
            urls.TooMany ? [new { parameter = "pageUrls", problem = "COUNT" }] : [.. urls.Broken.Select(b => new { parameter = "pageUrls", index = b.Index, rule = b.Rule })]);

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

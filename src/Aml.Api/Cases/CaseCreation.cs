using System.Text.Json;
using Aml.Api.Host;
using Aml.Core.Cases;
using Aml.Hosting.Host;
using Aml.Services.Cases.CaseJobs;
using Aml.Services.Cases.Intake;
using Microsoft.AspNetCore.Http.HttpResults;
using static Aml.Api.Cases.CaseUploads;
using static Aml.Api.Host.Uploads;

namespace Aml.Api.Cases;

internal static class CaseCreation
{
    private static readonly string[] RefParameters = ["subjectRef", "triggerEventId"];

    private static readonly string ItemFix = $"Send subjectRef, triggerEventId and files: .txt, .html or .htm files up to {MaxSizeText} each.";

    public static async Task<(CaseTaken? Taken, ProblemHttpResult? Error)> FromFormAsync(HttpRequest request, CaseIntake intake, CancellationToken ct)
    {
        IFormCollection form;
        try
        {
            form = await request.ReadFormAsync(ct);
        }
        catch (Exception e) when (e is InvalidDataException or IOException and not BadHttpRequestException)
        {
            return (null, ProblemResponses.Invalid("The body is not a readable multipart form.", ItemFix, new { parameter = "body" }));
        }
        if (RequestFields.Unknown<CaseUploadForm>(form) is { } unknown) return (null, unknown);
        if (RefsRefused(form) is { } refsRefused) return (null, refsRefused);
        if (SearchListField(form, out var searchList) is { } searchError) return (null, searchError);
        var urls = PageUrls.Read(form["pageUrls"].ToArray());
        if (!urls.Taken) return (null, CaseProblems.PageUrlsRefused(CaseProblems.PageUrlErrors(urls)));
        var upload = new UploadedFiles(form.Files);
        var taken = await intake.CreateAsync(form["subjectRef"].ToString(), new TriggerEventId(form["triggerEventId"].ToString()),
            new CaseUpload(upload.ReadAsync, [.. form["documentIds"].OfType<string>()], searchList, urls), ct);
        return taken.Match<(CaseTaken?, ProblemHttpResult?)>(t => (t, null), refusal => (null, CaseProblems.Refused(refusal, upload.Problem)));
    }

    private static ProblemHttpResult? RefsRefused(IFormCollection form)
    {
        var errors = RefErrors(form["subjectRef"].ToString(), form["triggerEventId"].ToString());
        errors.AddRange(RefParameters.Where(p => form[p].Count > 1).Select(p => (object)new { parameter = p, problem = "REPEATED" }));
        return errors.Count == 0 ? null
            : ProblemResponses.Invalid($"subjectRef and triggerEventId are required, once each, up to {MaxRefLength} characters.", ItemFix, [.. errors]);
    }

    public static async Task<(CaseTaken? Taken, ProblemHttpResult? Error)> FromJsonAsync(HttpRequest request, CaseIntake intake, CancellationToken ct)
    {
        var (item, unread) = await ReadItemAsync(request, ct);
        if ((unread ?? ItemRefused(item)) is { } refused) return (null, refused);
        var urls = PageUrls.Read(item!.PageUrls);
        if (!urls.Taken) return (null, CaseProblems.PageUrlsRefused(CaseProblems.PageUrlErrors(urls)));
        return (await intake.CreateAsync(item, urls, ct)).Match<(CaseTaken?, ProblemHttpResult?)>(t => (t, null), documents => (null, CaseProblems.Documents(documents)));
    }

    private static async Task<(BatchItemRequest? Item, ProblemHttpResult? Unread)> ReadItemAsync(HttpRequest request, CancellationToken ct)
    {
        if (!request.HasJsonContentType())
            return (null, ProblemResponses.Invalid("Send multipart/form-data or application/json.", ItemFix, new { parameter = "Content-Type" }));
        try
        {
            return (await request.ReadFromJsonAsync<BatchItemRequest>(ct), null);
        }
        catch (JsonException e) when (RequestFields.Unknown(e, typeof(BatchItemRequest)) is { } unknown)
        {
            return (null, unknown);
        }
        catch (Exception e) when (e is JsonException or InvalidOperationException)
        {
            return (null, ProblemResponses.Invalid("The body is not a JSON object with subjectRef, triggerEventId and files.", ItemFix, new { parameter = "body" }));
        }
    }

    private static ProblemHttpResult? ItemRefused(BatchItemRequest? item)
    {
        var validation = ValidateItem(item);
        if (item is null || validation.ReferenceErrorCount > 0 || !validation.HasFiles)
            return ProblemResponses.Invalid($"subjectRef and triggerEventId (up to {MaxRefLength} characters) and files are required.", ItemFix, [.. validation.Errors]);
        return validation.Errors.Count > 0 ? Problems.FilesRefused([.. validation.Errors]) : null;
    }
}

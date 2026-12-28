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

internal sealed record CaseSent(string SubjectRef, string TriggerEventId, CaseUpload Upload);

internal static class CaseCreation
{
    private static readonly string[] RefParameters = ["subjectRef", "triggerEventId"];

    private static readonly string ItemFix = $"Send subjectRef, triggerEventId and files: .txt, .html or .htm files up to {MaxSizeText} each.";

    public static async Task<(CaseSent? Sent, ProblemHttpResult? Error)> ReadFormAsync(HttpRequest request, CancellationToken ct)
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
        var (files, filesRefused) = await SentFilesAsync(form.Files, ct);
        if (files is null) return (null, filesRefused);
        var upload = new CaseUpload(files, [.. form["documentIds"].OfType<string>()], searchList, urls);
        return (new(form["subjectRef"].ToString(), form["triggerEventId"].ToString(), upload), null);
    }

    private static ProblemHttpResult? RefsRefused(IFormCollection form)
    {
        var errors = RefErrors(form["subjectRef"].ToString(), form["triggerEventId"].ToString());
        errors.AddRange(RefParameters.Where(p => form[p].Count > 1).Select(p => (object)new { parameter = p, problem = "REPEATED" }));
        return errors.Count == 0 ? null
            : ProblemResponses.Invalid($"subjectRef and triggerEventId are required, once each, up to {MaxRefLength} characters.", ItemFix, [.. errors]);
    }

    public static async Task<(CaseSent? Sent, ProblemHttpResult? Error)> ReadJsonAsync(HttpRequest request, CancellationToken ct)
    {
        var (item, unread) = await ReadItemAsync(request, ct);
        if ((unread ?? ItemRefused(item)) is { } refused) return (null, refused);
        var urls = PageUrls.Read(item!.PageUrls);
        if (!urls.Taken) return (null, CaseProblems.PageUrlsRefused(CaseProblems.PageUrlErrors(urls)));
        var files = item.Files.ToDictionary(f => f.Key, f => SentFile.Of(f.Value));
        var upload = new CaseUpload(files, item.DocumentIds ?? [], item.SearchList, urls);
        return (new(item.SubjectRef, item.TriggerEventId, upload), null);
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
        var files = ItemFileErrors(item);
        if (MissingParts(item) is { Count: > 0 } missing)
            return ProblemResponses.Invalid($"subjectRef and triggerEventId (up to {MaxRefLength} characters) and files are required.", ItemFix, [.. missing, .. files]);
        return files.Count > 0 ? Problems.FilesRefused([.. files]) : null;
    }
}

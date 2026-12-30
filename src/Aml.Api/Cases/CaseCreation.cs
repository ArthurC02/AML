using System.Text;
using System.Text.Json;
using Aml.Api.Host;
using Aml.Core.Cases;
using Aml.Core.Cases.State;
using Aml.Core.PublicTextReading.Documents;
using Aml.Hosting.Host;
using Aml.Services.Cases.CaseJobs;
using Microsoft.AspNetCore.Http.HttpResults;
using static Aml.Api.Cases.CaseUploads;
using static Aml.Api.Host.Uploads;

namespace Aml.Api.Cases;

internal sealed record CreateCaseRequest(string SubjectRef, string TriggerEventId, IReadOnlyDictionary<string, string> Files, bool SearchList = false, IReadOnlyList<string?>? PageUrls = null);

internal sealed record CaseSent(NewCase Asked, CaseUpload Upload)
{
    public CaseSent(string subjectRef, string triggerEventId, CaseUpload upload)
        : this(new NewCase(new(Guid.CreateVersion7().ToString()), subjectRef, new TriggerEventId(triggerEventId)), upload) { }
}

internal static class CaseCreation
{
    private static readonly string[] RefParameters = ["subjectRef", "triggerEventId"];

    private static readonly string CaseFix = $"Send subjectRef, triggerEventId and files: .txt, .html or .htm files up to {MaxSizeText} each.";

    public static async Task<(CaseSent? Sent, ProblemHttpResult? Error)> ReadFormAsync(HttpRequest request, CancellationToken ct)
    {
        IFormCollection form;
        try
        {
            form = await request.ReadFormAsync(ct);
        }
        catch (Exception e) when (e is InvalidDataException or IOException and not BadHttpRequestException)
        {
            return (null, ProblemResponses.Invalid("The body is not a readable multipart form.", CaseFix, new { parameter = "body" }));
        }
        if ((RequestFields.Unknown<CaseUploadForm>(form) ?? RefsRefused(form)) is { } refused) return (null, refused);
        var (upload, uploadRefused) = await ReadUploadAsync(form, form.Files, ct);
        return upload is null ? (null, uploadRefused) : (new(form["subjectRef"].ToString(), form["triggerEventId"].ToString(), upload), null);
    }

    private static ProblemHttpResult? RefsRefused(IFormCollection form)
    {
        var errors = RefErrors(form["subjectRef"].ToString(), form["triggerEventId"].ToString());
        errors.AddRange(RefParameters.Where(p => form[p].Count > 1).Select(p => (object)new { parameter = p, problem = "REPEATED" }));
        return errors.Count == 0 ? null
            : ProblemResponses.Invalid($"subjectRef and triggerEventId are required, once each, up to {MaxRefLength} characters.", CaseFix, [.. errors]);
    }

    public static async Task<(CaseSent? Sent, ProblemHttpResult? Error)> ReadJsonAsync(HttpRequest request, CancellationToken ct)
    {
        var (body, unread) = await ReadBodyAsync(request, ct);
        if ((unread ?? BodyRefused(body)) is { } refused) return (null, refused);
        var urls = PageUrls.Read(body!.PageUrls);
        if (!urls.Taken) return (null, CaseProblems.PageUrlsRefused(urls));
        var files = body.Files.ToDictionary(f => f.Key, f => Encoding.UTF8.GetBytes(f.Value));
        return (new(body.SubjectRef, body.TriggerEventId, new CaseUpload(files, body.SearchList, urls.Canonical)), null);
    }

    private static async Task<(CreateCaseRequest? Body, ProblemHttpResult? Unread)> ReadBodyAsync(HttpRequest request, CancellationToken ct)
    {
        if (!request.HasJsonContentType())
            return (null, ProblemResponses.Invalid("Send multipart/form-data or application/json.", CaseFix, new { parameter = "Content-Type" }));
        try
        {
            return (await request.ReadFromJsonAsync<CreateCaseRequest>(ct), null);
        }
        catch (JsonException e) when (RequestFields.Unknown(e, typeof(CreateCaseRequest)) is { } unknown)
        {
            return (null, unknown);
        }
        catch (Exception e) when (e is JsonException or InvalidOperationException)
        {
            return (null, ProblemResponses.Invalid("The body is not a JSON object with subjectRef, triggerEventId and files.", CaseFix, new { parameter = "body" }));
        }
    }

    private static ProblemHttpResult? BodyRefused(CreateCaseRequest? body)
    {
        object[] files = [.. FileErrors([.. (body?.Files ?? new Dictionary<string, string>()).Select(f => (f.Key, f.Value is null ? -1L : Utf8Size(f.Value)))])];
        if (MissingParts(body) is { Count: > 0 } missing)
            return ProblemResponses.Invalid($"subjectRef and triggerEventId (up to {MaxRefLength} characters) and files are required.", CaseFix, [.. missing, .. files]);
        return files.Length > 0 ? Problems.FilesRefused(files) : null;
    }
}

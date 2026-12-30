using Aml.Core.PublicTextReading.Documents;
using Aml.Hosting.Host;
using Aml.Services.Cases.CaseJobs;
using Microsoft.AspNetCore.Http.HttpResults;
using static Aml.Api.Host.Uploads;

namespace Aml.Api.Cases;

internal static class CaseUploads
{
    public const int MaxRefLength = 128;

    public static List<object> MissingParts(CreateCaseRequest? body)
    {
        if (body is null) return [new { parameter = "body" }];
        var errors = RefErrors(body.SubjectRef, body.TriggerEventId);
        if (body.Files is not { Count: > 0 }) errors.Add(new { parameter = "files" });
        return errors;
    }

    public static List<object> RefErrors(string? subjectRef, string? triggerEventId) =>
        new[] { ("subjectRef", subjectRef), ("triggerEventId", triggerEventId) }
            .Where(r => string.IsNullOrWhiteSpace(r.Item2) || r.Item2.Length > MaxRefLength || r.Item2.Trim() != r.Item2 || r.Item2.Any(IsInvisible))
            .Select(r => (object)new { parameter = r.Item1, problem = string.IsNullOrWhiteSpace(r.Item2) ? "MISSING" : "MALFORMED" })
            .ToList();

    public static async Task<(CaseUpload? Upload, ProblemHttpResult? Refused)> ReadUploadAsync(IFormCollection form, IFormFileCollection sent, CancellationToken ct)
    {
        if (SearchListField(form, out var searchList) is { } searchError) return (null, searchError);
        var urls = PageUrls.Read(form["pageUrls"].ToArray());
        if (!urls.Taken) return (null, CaseProblems.PageUrlsRefused(urls));
        var (files, refused) = await ReadBytesAsync(sent, ct);
        return (files is null ? null : new(files, searchList, urls.Canonical), refused);
    }

    private static ProblemHttpResult? SearchListField(IFormCollection form, out bool searchList)
    {
        searchList = false;
        var values = form["searchList"];
        if (values.Count == 0 || (values.Count == 1 && string.IsNullOrEmpty(values[0]))) return null;
        if (values.Count == 1 && bool.TryParse(values[0], out searchList)) return null;
        return ProblemResponses.Invalid("searchList must be true or false, once.", "Send searchList=true to search the list database for candidates, or leave it out.",
            new { parameter = "searchList", problem = "MALFORMED" });
    }
}

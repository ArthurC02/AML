using Aml.Hosting.Host;
using Aml.Infra.SharedKernel.Html;
using Aml.Services.Cases.CaseJobs;
using Aml.Services.Cases.Intake;
using Microsoft.AspNetCore.Http.HttpResults;
using static Aml.Api.Host.Uploads;

namespace Aml.Api.Cases;

internal static class CaseUploads
{
    public const int MaxRefLength = 128;

    public static List<object> MissingParts(BatchItemRequest? item)
    {
        if (item is null) return [new { parameter = "body" }];
        var errors = RefErrors(item.SubjectRef, item.TriggerEventId);
        if (item.Files is not { Count: > 0 }) errors.Add(new { parameter = "files" });
        return errors;
    }

    public static List<object> ItemFileErrors(BatchItemRequest? item) =>
        [.. FileErrors((item?.Files ?? new Dictionary<string, string>()).Select(f => (f.Key, f.Value is null ? -1L : Utf8Size(f.Value))).ToList())];

    public static List<object> RefErrors(string? subjectRef, string? triggerEventId) =>
        new[] { ("subjectRef", subjectRef), ("triggerEventId", triggerEventId) }
            .Where(r => string.IsNullOrWhiteSpace(r.Item2) || r.Item2.Length > MaxRefLength || r.Item2.Trim() != r.Item2 || r.Item2.Any(IsInvisible))
            .Select(r => (object)new { parameter = r.Item1, problem = string.IsNullOrWhiteSpace(r.Item2) ? "MISSING" : "MALFORMED" })
            .ToList();

    public static ProblemHttpResult? SearchListField(IFormCollection form, out bool searchList)
    {
        searchList = false;
        var values = form["searchList"];
        if (values.Count == 0 || (values.Count == 1 && string.IsNullOrEmpty(values[0]))) return null;
        if (values.Count == 1 && bool.TryParse(values[0], out searchList)) return null;
        return ProblemResponses.Invalid("searchList must be true or false, once.", "Send searchList=true to search the list database for candidates, or leave it out.",
            new { parameter = "searchList", problem = "MALFORMED" });
    }

    public static async Task<(Dictionary<string, SentFile>? Files, ProblemHttpResult? Refused)> SentFilesAsync(IFormFileCollection files, CancellationToken ct)
    {
        var (bytes, refused) = await ReadBytesAsync(files, ct);
        return (bytes?.ToDictionary(f => f.Key, f => new SentFile(f.Value, TextFiles.Decode(f.Value, out _))), refused);
    }
}

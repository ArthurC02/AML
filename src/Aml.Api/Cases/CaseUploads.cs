using Aml.Api.Host;
using Aml.Services.Cases.CaseJobs;
using Microsoft.AspNetCore.Http.HttpResults;
using static Aml.Api.Host.Uploads;

namespace Aml.Api.Cases;

/// <summary>A Case's request as uploaded: its references and files, checked by one rule for every intake.</summary>
internal static class CaseUploads
{
    /// <summary>Longest subjectRef or triggerEventId: an identifier of the bank's systems, not free text.</summary>
    public const int MaxRefLength = 128;

    public static List<object> ItemErrors(BatchItemRequest? item) => ValidateItem(item).Errors;

    internal static ItemValidation ValidateItem(BatchItemRequest? item)
    {
        if (item is null) return new([new { parameter = "body" }], 0, false);
        var references = RefErrors(item.SubjectRef, item.TriggerEventId);
        var errors = new List<object>(references);
        var hasFiles = item.Files is { Count: > 0 };
        if (!hasFiles) errors.Add(new { parameter = "files" });
        else errors.AddRange(FileErrors(item.Files.Select(f => (f.Key, f.Value is null ? -1L : Utf8Size(f.Value))).ToList()));
        return new ItemValidation(errors, references.Count, hasFiles);
    }

    /// <summary>One rule for every intake.</summary>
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
        return Problems.Of(Problems.InvalidRequest, "searchList must be true or false, once.", "Send searchList=true to search the list database for candidates, or leave it out.",
            new { parameter = "searchList", problem = "MALFORMED" });
    }
}

/// <summary>A multipart upload's files, read when the Case's intake asks for them, with the host's file checks; a refusal keeps its problem.</summary>
internal sealed class UploadedFiles(IFormFileCollection files)
{
    public ProblemHttpResult? Problem { get; private set; }

    public async Task<IReadOnlyDictionary<string, byte[]>?> ReadAsync(CancellationToken ct)
    {
        var (bytes, problem) = await ReadBytesAsync(files, ct);
        Problem = problem;
        return bytes;
    }
}

internal sealed record ItemValidation(List<object> Errors, int ReferenceErrorCount, bool HasFiles);

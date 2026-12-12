using System.Text;
using Aml.Api.Host;
using Aml.Core.Cases;
using Aml.Core.PublicTextReading.Pages;
using Aml.Infra.Cases.Txt;
using Aml.Services.Cases;
using Aml.Services.PartiesAndLists;
using Aml.Services.Ports;
using Microsoft.AspNetCore.Http.HttpResults;
using static Aml.Api.Host.Uploads;

namespace Aml.Api.Cases;

/// <summary>A Case's input as uploaded: its references, its files, with the list search's files and the pages it names added.</summary>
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

    /// <param name="urls">Received only once the files are read and searched.</param>
    public static async Task<(CaseInput? Input, Dictionary<string, string>? Contents, ProblemHttpResult? Error)> ReadUploadAsync(IFormFileCollection files,
        IReadOnlyDictionary<string, string> pages, ListService? search, CancellationToken ct, CasePagesService? casePages = null, PageUrls? urls = null)
    {
        var (bytes, error) = await ReadBytesAsync(files, ct);
        if (bytes is null) return (null, null, error);
        PutTexts(bytes, pages);
        var input = TxtCaseReader.ReadFiles(bytes);
        if (search is not null)
        {
            TxtCaseReader.RequireFilesOfTableRows(input, bytes.Keys);
            PutTexts(bytes, await CaseListSearch.FilesAsync(search, input.Subject, bytes.Keys, ct));
            input = TxtCaseReader.ReadFiles(bytes);
        }
        if (casePages is not null && urls is { Canonical.Count: > 0 })
        {
            PutTexts(bytes, (await casePages.ReceiveAsync([urls], ct))[0]);
            input = TxtCaseReader.ReadFiles(bytes);
        }
        return (input, DecodeAll(bytes), null);
    }

    // A text under a name already uploaded replaces that file.
    private static void PutTexts(Dictionary<string, byte[]> bytes, IReadOnlyDictionary<string, string> texts)
    {
        foreach (var (name, text) in texts) bytes[name] = Encoding.UTF8.GetBytes(text);
    }

    public static Task<(IReadOnlyDictionary<string, string> Files, CaseInput Input)> SearchListAsync(IReadOnlyDictionary<string, string> files, ListService lists, CancellationToken ct) =>
        SearchListAsync(files, TxtCaseReader.ReadFiles(files), lists, ct);

    private static async Task<(IReadOnlyDictionary<string, string> Files, CaseInput Input)> SearchListAsync(IReadOnlyDictionary<string, string> files, CaseInput input,
        ListService lists, CancellationToken ct)
    {
        TxtCaseReader.RequireFilesOfTableRows(input, files.Keys);
        var added = await CaseListSearch.FilesAsync(lists, input.Subject, files.Keys, ct);
        var all = files.Concat(added.Where(a => !files.ContainsKey(a.Key))).ToDictionary(f => f.Key, f => f.Value);
        return (all, TxtCaseReader.ReadFiles(all));
    }

    /// <summary>Null for unreadable files: the item fails as INVALID_INPUT when its job runs. A file the search refuses
    /// throws, refusing the whole batch.</summary>
    public static async Task<IReadOnlyDictionary<string, string>?> SearchedFilesAsync(IReadOnlyDictionary<string, string> files, ListService lists, CancellationToken ct)
    {
        CaseInput input;
        try
        {
            input = TxtCaseReader.ReadFiles(files);
        }
        catch (CaseInputException)
        {
            return null;
        }
        return (await SearchListAsync(files, input, lists, ct)).Files;
    }

    public static ProblemHttpResult? SearchListField(IFormCollection form, out bool searchList)
    {
        searchList = false;
        var values = form["searchList"];
        if (values.Count == 0 || (values.Count == 1 && string.IsNullOrEmpty(values[0]))) return null;
        if (values.Count == 1 && bool.TryParse(values[0], out searchList)) return null;
        return Problems.Of(Problems.InvalidRequest, "searchList must be true or false, once.", "Send searchList=true to search the list database for candidates, or leave it out.",
            new { parameter = "searchList", problem = "MALFORMED" });
    }

    public static async Task<(PinnedPages? Pinned, ProblemHttpResult? Error)> PinAsync(IReceivedPages pages, IReadOnlyCollection<string>? pageIds, CancellationToken ct)
    {
        if (pageIds is not { Count: > 0 }) return (new PinnedPages(new Dictionary<string, string>(), [], []), null);
        var pinned = await pages.PinAsync(pageIds, ct);
        return CaseProblems.Pages(pinned) is { } problem ? (null, problem) : (pinned, null);
    }

    /// <summary>Received only once the files are read and searched.</summary>
    public static async Task<(IReadOnlyDictionary<string, string> Files, CaseInput Input)> ReceiveUrlsAsync(CasePagesService casePages, PageUrls urls,
        IReadOnlyDictionary<string, string> files, CaseInput input, CancellationToken ct)
    {
        if (urls.Canonical.Count == 0) return (files, input);
        var all = WithPages(files, (await casePages.ReceiveAsync([urls], ct))[0]);
        return (all, TxtCaseReader.ReadFiles(all));
    }

    /// <summary>A page pinned by both pageIds and pageUrls is one file, read once.</summary>
    public static IReadOnlyDictionary<string, string> WithPages(IReadOnlyDictionary<string, string> files, IReadOnlyDictionary<string, string> pages)
    {
        if (pages.Count == 0) return files;
        var all = new Dictionary<string, string>(files);
        foreach (var (name, text) in pages) all[name] = text;
        return all;
    }
}

internal sealed record ItemValidation(List<object> Errors, int ReferenceErrorCount, bool HasFiles);

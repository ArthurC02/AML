using System.Text;
using Aml.Core.Cases;
using Aml.Core.Pages;
using Aml.Infra.Txt;
using Aml.Services;
using Microsoft.AspNetCore.Http.HttpResults;

namespace Aml.Api.Endpoints;

internal static class Uploads
{
    private const int BytesPerMegabyte = 1024 * 1024;

    public const int MaxBytes = Aml.Hosting.HostSetup.MaxFileBytes;

    public static readonly string MaxSizeText = $"{MaxBytes / BytesPerMegabyte} MB";

    /// <summary>Longest subjectRef or triggerEventId: an identifier of the bank's systems, not free text.</summary>
    public const int MaxRefLength = 128;

    private const int MaxNameLength = 255, MaxShownNameLength = 100;

    public static readonly string FileFix =
        $"Send each file once, as .txt, .html or .htm of at most {MaxSizeText}, under a plain name (no folder, control or reserved characters \\ / : * ? \" < > |).";

    public static bool Accepted(string name) => Path.GetExtension(name).ToLowerInvariant() is ".txt" or ".html" or ".htm";

    /// <summary>Every problem of one item, in the shape of a problem's errors[]; empty when the item is usable.</summary>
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

    /// <summary>A missing, overlong or control-character subjectRef or triggerEventId; one rule for every intake.</summary>
    public static List<object> RefErrors(string? subjectRef, string? triggerEventId) =>
        new[] { ("subjectRef", subjectRef), ("triggerEventId", triggerEventId) }
            .Where(r => string.IsNullOrWhiteSpace(r.Item2) || r.Item2.Length > MaxRefLength || r.Item2.Trim() != r.Item2 || r.Item2.Any(IsInvisible))
            .Select(r => (object)new { parameter = r.Item1, problem = string.IsNullOrWhiteSpace(r.Item2) ? "MISSING" : "MALFORMED" })
            .ToList();

    /// <summary>
    /// Files that cannot be read: type, size (-1: no content), a name that is not plain, or two names that read as one
    /// (letter case is ignored). The same rule for multipart and JSON; the name shown is cut to 100 characters.
    /// </summary>
    public static IEnumerable<object> FileErrors(IReadOnlyList<(string Name, long Size)> files)
    {
        var repeated = files.GroupBy(f => f.Name, StringComparer.OrdinalIgnoreCase).Where(g => g.Count() > 1).Select(g => g.Key).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var (name, size) in files)
        {
            var problem = !Accepted(name) ? "TYPE" : size < 0 ? "MISSING" : size > MaxBytes ? "SIZE"
                : !IsPlainFileName(name) ? "NAME" : repeated.Contains(name) ? "DUPLICATE" : null;
            if (problem is not null) yield return new { file = Aml.Core.Shared.TextCharacters.Head(name, MaxShownNameLength), size = Math.Max(size, 0), problem };
        }
    }

    // A control or format character (U+200B, U+202E …): invisible in a log or a screen, so "A" and "A​" would look alike.
    private static bool IsInvisible(char c) => char.IsControl(c) || char.GetUnicodeCategory(c) == System.Globalization.UnicodeCategory.Format;

    // One fixed character set, not the OS's: a name is accepted or refused the same on Windows and Linux. ".txt" alone has no name.
    private static bool IsPlainFileName(string name) =>
        name.Length is > 0 and <= MaxNameLength && Path.GetFileNameWithoutExtension(name).Trim().Length > 0
        && name.IndexOfAny(['\\', '/', ':', '*', '?', '"', '<', '>', '|']) < 0 && !name.Any(IsInvisible);

    // A UTF-8 byte count is never below the character count, so a text far over the limit is not counted.
    private static long Utf8Size(string text) => text.Length > MaxBytes ? text.Length : Encoding.UTF8.GetByteCount(text);

    /// <summary>The file name a client sent, without any folder (either separator, on any OS).</summary>
    private static string NameOf(string clientName) => clientName[(clientName.LastIndexOfAny(['/', '\\']) + 1)..];

    public static async Task<(Dictionary<string, byte[]>? Bytes, ProblemHttpResult? Error)> ReadBytesAsync(IFormFileCollection files, CancellationToken ct)
    {
        if (files.Count == 0)
            return (null, Problems.Of(Problems.InvalidRequest, "No files uploaded", "Send the export files as multipart form field 'files'.", new { parameter = "files" }));
        // Two files reading as one name are refused, not one dropped; a client's folder is never echoed back.
        var names = files.Select(f => NameOf(f.FileName)).ToList();
        if (FileErrors(names.Zip(files, (n, f) => (n, f.Length)).ToList()).ToArray() is { Length: > 0 } refused)
            return (null, Problems.Of(Problems.UnsupportedFile, "Some files cannot be read", FileFix, refused));
        var bytes = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase);
        foreach (var (f, name) in files.Zip(names))
        {
            using var buffer = new MemoryStream();
            await f.CopyToAsync(buffer, ct);
            bytes[name] = buffer.ToArray();
        }
        return (bytes, null);
    }

    public static async Task<(Dictionary<string, string>? Contents, ProblemHttpResult? Error)> ReadFilesAsync(IFormFileCollection files, CancellationToken ct)
    {
        var (bytes, error) = await ReadBytesAsync(files, ct);
        return (bytes is null ? null : DecodeAll(bytes), error);
    }

    /// <param name="pages">The snapshot files of the pages the request names (<see cref="PagePinning.PinAsync"/>), read with the upload.</param>
    /// <param name="search">The list database when the request asks for the list search (searchList); its files are added after the subject is read.</param>
    /// <param name="urls">The Case's URLs (pageUrls), taken: received (<see cref="CasePagesService.ReceiveAsync"/>) only once the
    /// files are read and searched, their pages' files added and the input read once more.</param>
    public static async Task<(CaseInput? Input, Dictionary<string, string>? Contents, ProblemHttpResult? Error)> ReadUploadAsync(IFormFileCollection files,
        IReadOnlyDictionary<string, string> pages, ListService? search, CancellationToken ct, CasePagesService? casePages = null, PageUrls? urls = null)
    {
        var (bytes, error) = await ReadBytesAsync(files, ct);
        if (bytes is null) return (null, null, error);
        foreach (var (name, text) in pages) bytes[name] = Encoding.UTF8.GetBytes(text);
        var input = TxtCaseReader.ReadFiles(bytes);
        if (search is not null)
        {
            TxtCaseReader.RequireFilesOfTableRows(input, bytes.Keys);
            foreach (var (name, text) in await search.SearchFilesAsync(input.Subject, bytes.Keys, ct)) bytes[name] = Encoding.UTF8.GetBytes(text);
            input = TxtCaseReader.ReadFiles(bytes);
        }
        if (casePages is not null && urls is { Canonical.Count: > 0 })
        {
            foreach (var (name, text) in (await casePages.ReceiveAsync([urls], ct))[0]) bytes[name] = Encoding.UTF8.GetBytes(text);
            input = TxtCaseReader.ReadFiles(bytes);
        }
        return (input, DecodeAll(bytes), null);
    }

    /// <summary>The item's files with the list search's files added when it asks for the search (searchList), read once more.</summary>
    public static Task<(IReadOnlyDictionary<string, string> Files, CaseInput Input)> SearchListAsync(IReadOnlyDictionary<string, string> files, ListService lists, CancellationToken ct) =>
        SearchListAsync(files, TxtCaseReader.ReadFiles(files), lists, ct);

    private static async Task<(IReadOnlyDictionary<string, string> Files, CaseInput Input)> SearchListAsync(IReadOnlyDictionary<string, string> files, CaseInput input,
        ListService lists, CancellationToken ct)
    {
        TxtCaseReader.RequireFilesOfTableRows(input, files.Keys);
        var added = await lists.SearchFilesAsync(input.Subject, files.Keys, ct);
        var all = files.Concat(added.Where(a => !files.ContainsKey(a.Key))).ToDictionary(f => f.Key, f => f.Value);
        return (all, TxtCaseReader.ReadFiles(all));
    }

    /// <summary>
    /// A batch item's files with the list search's added, or null when the files cannot be read: that item then fails as
    /// INVALID_INPUT when its job runs, as without the search. A readable item sending a file the search refuses
    /// (<see cref="TxtCaseReader.RequireFilesOfTableRows"/>) throws, refusing the whole batch.
    /// </summary>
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

    /// <summary>The searchList form field: absent or empty is false; anything but true or false is INVALID_REQUEST.</summary>
    public static ProblemHttpResult? SearchListField(IFormCollection form, out bool searchList)
    {
        searchList = false;
        var values = form["searchList"];
        if (values.Count == 0 || (values.Count == 1 && string.IsNullOrEmpty(values[0]))) return null;
        if (values.Count == 1 && bool.TryParse(values[0], out searchList)) return null;
        return Problems.Of(Problems.InvalidRequest, "searchList must be true or false, once.", "Send searchList=true to search the list database for candidates, or leave it out.",
            new { parameter = "searchList", problem = "MALFORMED" });
    }

    /// <summary>The named pages pinned, or the problem when one is not READ (PAGE_UNUSABLE, PAGE_NOT_READY).</summary>
    public static async Task<(PinnedPages? Pinned, ProblemHttpResult? Error)> PinAsync(IReceivedPages pages, IReadOnlyCollection<string>? pageIds, CancellationToken ct)
    {
        if (pageIds is not { Count: > 0 }) return (new PinnedPages(new Dictionary<string, string>(), [], []), null);
        var pinned = await pages.PinAsync(pageIds, ct);
        return Problems.Pages(pinned) is { } problem ? (null, problem) : (pinned, null);
    }

    /// <summary>The Case's files and input with the pages its URLs (taken) give added, received
    /// (<see cref="CasePagesService.ReceiveAsync"/>) once the files are read and searched, and the input read once more; as
    /// they are without URLs.</summary>
    public static async Task<(IReadOnlyDictionary<string, string> Files, CaseInput Input)> ReceiveUrlsAsync(CasePagesService casePages, PageUrls urls,
        IReadOnlyDictionary<string, string> files, CaseInput input, CancellationToken ct)
    {
        if (urls.Canonical.Count == 0) return (files, input);
        var all = WithPages(files, (await casePages.ReceiveAsync([urls], ct))[0]);
        return (all, TxtCaseReader.ReadFiles(all));
    }

    /// <summary>The files with the pages' files added; a page pinned by both pageIds and pageUrls is one file, read once.</summary>
    public static IReadOnlyDictionary<string, string> WithPages(IReadOnlyDictionary<string, string> files, IReadOnlyDictionary<string, string> pages)
    {
        if (pages.Count == 0) return files;
        var all = new Dictionary<string, string>(files);
        foreach (var (name, text) in pages) all[name] = text;
        return all;
    }

    private static Dictionary<string, string> DecodeAll(Dictionary<string, byte[]> bytes) =>
        bytes.ToDictionary(b => b.Key, b => TxtCaseReader.Decode(b.Value, out _));
}

internal sealed record ItemValidation(List<object> Errors, int ReferenceErrorCount, bool HasFiles);

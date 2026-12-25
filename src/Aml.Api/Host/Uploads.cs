using System.Text;
using Aml.Infra.SharedKernel.Html;
using Microsoft.AspNetCore.Http.HttpResults;

namespace Aml.Api.Host;

/// <summary>The host's checks of an uploaded file, the same for every intake: type, size, name.</summary>
internal static class Uploads
{
    private const int BytesPerMegabyte = 1024 * 1024;

    public const int MaxBytes = Aml.Hosting.Host.HostSetup.MaxFileBytes;

    public static readonly string MaxSizeText = $"{MaxBytes / BytesPerMegabyte} MB";

    private const int MaxNameLength = 255, MaxShownNameLength = 100;

    public static readonly string FileFix =
        $"Send each file once, as .txt, .html or .htm of at most {MaxSizeText}, under a plain name (no folder, control or reserved characters \\ / : * ? \" < > |).";

    public static bool Accepted(string name) => Path.GetExtension(name).ToLowerInvariant() is ".txt" or ".html" or ".htm";

    /// <summary>The same rule for multipart and JSON; size -1 is no content.</summary>
    public static IEnumerable<object> FileErrors(IReadOnlyList<(string Name, long Size)> files)
    {
        var repeated = files.GroupBy(f => f.Name, StringComparer.OrdinalIgnoreCase).Where(g => g.Count() > 1).Select(g => g.Key).ToHashSet(StringComparer.OrdinalIgnoreCase);
        return files.Select(f => (f.Name, f.Size, Problem: FileProblem(f.Name, f.Size, repeated))).Where(f => f.Problem is not null)
            .Select(f => (object)new { file = Aml.Core.SharedKernel.TextCleaning.TextCharacters.Head(f.Name, MaxShownNameLength), size = Math.Max(f.Size, 0), problem = f.Problem });
    }

    private static string? FileProblem(string name, long size, HashSet<string> repeated) =>
        !Accepted(name) ? "TYPE" : size < 0 ? "MISSING" : size > MaxBytes ? "SIZE"
        : !IsPlainFileName(name) ? "NAME" : repeated.Contains(name) ? "DUPLICATE" : null;

    // A control or format character (U+200B, U+202E …): invisible in a log or a screen, so "A" and "A​" would look alike.
    public static bool IsInvisible(char c) => char.IsControl(c) || char.GetUnicodeCategory(c) == System.Globalization.UnicodeCategory.Format;

    // One fixed character set, not the OS's: a name is accepted or refused the same on Windows and Linux. ".txt" alone has no name.
    private static bool IsPlainFileName(string name) =>
        name.Length is > 0 and <= MaxNameLength && Path.GetFileNameWithoutExtension(name).Trim().Length > 0
        && name.IndexOfAny(['\\', '/', ':', '*', '?', '"', '<', '>', '|']) < 0 && !name.Any(IsInvisible);

    // A UTF-8 byte count is never below the character count, so a text far over the limit is not counted.
    public static long Utf8Size(string text) => text.Length > MaxBytes ? text.Length : Encoding.UTF8.GetByteCount(text);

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

    /// <summary>The texts by file name, and the names of the files that are not UTF-8 and were read as Big5.</summary>
    public static (Dictionary<string, string> Contents, IReadOnlyList<string> Fallback) DecodeAll(Dictionary<string, byte[]> bytes)
    {
        var read = bytes.Select(b => (b.Key, Text: TextFiles.Decode(b.Value, out var fallback), Fallback: fallback)).ToList();
        return (read.ToDictionary(f => f.Key, f => f.Text), [.. read.Where(f => f.Fallback).Select(f => f.Key)]);
    }
}

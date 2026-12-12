using System.Security.Cryptography;
using System.Text.RegularExpressions;
using Aml.Core.PartiesAndLists.Retrieval;
using Aml.Infra.PartiesAndLists.Txt;
using Aml.Infra.SharedKernel.Html;
using Aml.Services.Ports;

namespace Aml.Infra.Cases.Txt;

/// <summary>
/// One case's input files as the .txt export layout reads them, held in memory: each export file under its export name as
/// decoded text (an HTML page converted by HtmlExport), and every other file as an attachment, kept as it came. Files are
/// taken in name order ignoring case, the order a Windows folder lists them in; two names that differ only by case are one
/// file there, so here they are a duplicate on every platform.
/// </summary>
internal sealed partial class CaseExport
{
    public const string UnsupportedAttachment = "UNSUPPORTED_ATTACHMENT";
    public const string EncodingFallback = "ENCODING_FALLBACK";

    private const string GoldenCaseLabelFile = "expected.yaml";
    private const char ByteOrderMark = (char)0xFEFF;
    private const int MarkupSniffChars = 256;

    private readonly Dictionary<string, string> _exportTexts = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, byte[]> _attachments = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<string> _findings = [];

    /// <summary>SHA-256 of each source file's bytes, by source file name.</summary>
    public IReadOnlyDictionary<string, string> SourceHashes { get; }

    /// <summary>File-level findings, such as a file read in the Big5 fallback encoding.</summary>
    public IReadOnlyList<string> Findings => _findings;

    /// <summary>Every file: export files by export name, attachments by their own name.</summary>
    public IReadOnlyCollection<string> Names { get; }

    private CaseExport(List<(string Name, byte[] Content)> ordered)
    {
        foreach (var (name, content) in ordered) Add(name, content);
        SourceHashes = ordered.ToDictionary(s => s.Name, s => Convert.ToHexString(SHA256.HashData(s.Content))).AsReadOnly();
        Names = [.. _exportTexts.Keys, .. _attachments.Keys];
    }

    public static CaseExport Of(IEnumerable<(string Name, byte[] Content)> sources)
    {
        var ordered = sources.OrderBy(s => s.Name, StringComparer.OrdinalIgnoreCase).ToList();
        // In this order two names equal ignoring case stand side by side.
        if (ordered.Zip(ordered.Skip(1)).FirstOrDefault(p => string.Equals(p.First.Name, p.Second.Name, StringComparison.OrdinalIgnoreCase)).Second.Name is { } name)
            throw new CaseInputException(name, null, CaseInputException.Duplicate, $"Two input files named {name}");
        return new CaseExport(ordered);
    }

    private void Add(string name, byte[] content)
    {
        var known = IsKnown(ExportName(name));
        var target = known ? ExportName(name) : name;
        if (Contains(target))
            throw new CaseInputException(target, null, CaseInputException.Duplicate, $"Two input files read as {target}");
        if (!known)
        {
            _attachments[target] = content;
            return;
        }
        // A page is decoded by the same rules as a text file, not by its meta charset: the upload keeps the bytes, a
        // stored or JSON copy is text re-encoded as UTF-8, and both must read the same (a Big5 page with
        // <meta charset=big5>, re-encoded, would otherwise be read as Big5 again and garbled).
        var text = TextFiles.Decode(content, out var fallback);
        if (fallback) _findings.Add($"{EncodingFallback}:{name}");
        _exportTexts[target] = IsHtmlName(name) || LooksLikeMarkup(text)
            ? ReadOrMalformed(name, () => HtmlExport.ToExportText(text, DialectOf(Path.GetFileNameWithoutExtension(target)))).TrimStart(ByteOrderMark)
            : text;
    }

    /// <summary>Runs a read of <paramref name="file"/>, turning the failures a layout mismatch causes into a MALFORMED input problem.</summary>
    internal static T ReadOrMalformed<T>(string file, Func<T> read)
    {
        try
        {
            return read();
        }
        catch (Exception e) when (ProfileExportReader.IsUnreadable(e))
        {
            throw new CaseInputException(file, null, CaseInputException.Malformed, $"{file} is not in the export layout.", e);
        }
    }

    // The case table, customer and news exports share the plain layout.
    internal static HtmlExport.Dialect DialectOf(string stem) => stem switch
    {
        _ when stem.StartsWith("名單資料_", StringComparison.Ordinal) => ProfileExportReader.ProfileDialect,
        "客戶-關聯人背景資料" => new(HtmlExport.PairLayout.ColonLines, false),
        _ => HtmlExport.Plain,
    };

    public bool Contains(string name) => _exportTexts.ContainsKey(name) || _attachments.ContainsKey(name);

    /// <summary>
    /// A file's text: an export file as decoded, an attachment as File.ReadAllText reads a file (UTF-8 unless a byte order
    /// mark says otherwise), for a case table that names a file outside the export layout.
    /// </summary>
    /// <exception cref="KeyNotFoundException">No file has this name; check <see cref="Contains"/> first.</exception>
    public string Text(string name)
    {
        if (_exportTexts.TryGetValue(name, out var text)) return text;
        using var reader = new StreamReader(new MemoryStream(_attachments[name]));
        return reader.ReadToEnd();
    }

    /// <summary>A file's lines as File.ReadAllLines splits them: on \r\n, \r or \n, with no empty line after a final break.</summary>
    public string[] Lines(string name)
    {
        var lines = new List<string>();
        using var reader = new StringReader(Text(name));
        while (reader.ReadLine() is { } line) lines.Add(line);
        return [.. lines];
    }

    /// <summary>Attachments, and export files that still hold markup, in name order.</summary>
    public IEnumerable<string> UnsupportedAttachments() =>
        _attachments.Keys.Concat(_exportTexts.Where(f => LooksLikeMarkup(f.Value)).Select(f => f.Key))
            .Where(name => name != GoldenCaseLabelFile)
            .Order(StringComparer.OrdinalIgnoreCase)
            .Select(name => $"{UnsupportedAttachment}:{name}");

    // Per-Profile files (名單資料_<id>, 新聞資訊<n>_<id>) are known through ProfileFileNames, under their half-width name.
    [GeneratedRegex("^(案件資訊.*|客戶-背景資料|客戶-聯絡資料|客戶-關聯人背景資料)\\.txt$")]
    private static partial Regex KnownFile();

    private static bool IsKnown(string exportName) => KnownFile().IsMatch(exportName) || ProfileFileNames.Parse(exportName) is not null;

    private static bool IsHtmlName(string path) => Path.GetExtension(path).ToLowerInvariant() is ".html" or ".htm";

    // A per-Profile file's export name has half-width digits (名單資料_１２３.html → 名單資料_123.txt), so every reader finds
    // it under one name, and a half-width and a full-width copy of one file are a duplicate.
    private static string ExportName(string path)
    {
        var name = IsHtmlName(path) || Path.GetExtension(path).Equals(".txt", StringComparison.OrdinalIgnoreCase)
            ? Path.GetFileNameWithoutExtension(path) + ".txt"
            : Path.GetFileName(path);
        return ProfileFileNames.Parse(name)?.TxtName ?? name;
    }

    private static bool LooksLikeMarkup(string text) =>
        text.AsSpan(0, Math.Min(text.Length, MarkupSniffChars)).TrimStart([ByteOrderMark, ' ', '\r', '\n', '\t']).StartsWith('<');
}

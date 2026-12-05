using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using Aml.Core.Retrieval;
using Aml.Infra.Html;

namespace Aml.Infra.Txt;

/// <summary>
/// One case's input files as the .txt export layout reads them, held in memory: each export file under its export name as
/// decoded text (an HTML page converted by HtmlExport), and every other file as an attachment, kept as it came. Files are
/// taken in name order ignoring case, the order a Windows folder lists them in; two names that differ only by case are one
/// file there, so here they are a duplicate on every platform.
/// </summary>
internal sealed partial class CaseExport
{
    static CaseExport() => Encoding.RegisterProvider(CodePagesEncodingProvider.Instance); // Big5 fallback

    public const string UnsupportedAttachment = "UNSUPPORTED_ATTACHMENT";
    public const string EncodingFallback = "ENCODING_FALLBACK";

    private const string GoldenCaseLabelFile = "expected.yaml";
    private const char ByteOrderMark = (char)0xFEFF;
    private const int MarkupSniffChars = 256;
    private const int Big5CodePage = 950;

    private static readonly UTF8Encoding StrictUtf8 = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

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
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (name, _) in ordered)
            if (!seen.Add(name)) throw new CaseInputException(name, null, CaseInputException.Duplicate, $"Two input files named {name}");
        return new CaseExport(ordered);
    }

    private void Add(string name, byte[] content)
    {
        var known = IsKnown(ExportName(name));
        var target = known ? ExportName(name) : name;
        if (Contains(target))
            throw new CaseInputException(target, null, CaseInputException.Duplicate, $"Two input files read as {target}");
        if (!known) _attachments[target] = content;
        else
        {
            // A page is decoded by the same rules as a text file, not by its meta charset: the upload keeps the bytes, a
            // stored or JSON copy is text re-encoded as UTF-8, and both must read the same (a Big5 page with
            // <meta charset=big5>, re-encoded, would otherwise be read as Big5 again and garbled).
            var text = Decode(content, out var fallback);
            if (fallback) _findings.Add($"{EncodingFallback}:{name}");
            _exportTexts[target] = IsHtmlName(name) || LooksLikeMarkup(text)
                ? CaseInputException.ReadOrMalformed(name, () => HtmlExport.ToExportText(text, HtmlExport.KindOf(Path.GetFileNameWithoutExtension(target)))).TrimStart(ByteOrderMark)
                : text;
        }
    }

    /// <summary>UTF-16 when a byte order mark says so, else UTF-8, else Big5 with <paramref name="fallback"/> set.</summary>
    public static string Decode(byte[] bytes, out bool fallback)
    {
        fallback = false;
        if (bytes is [0xFF, 0xFE, ..]) return Encoding.Unicode.GetString(bytes, 2, bytes.Length - 2);
        if (bytes is [0xFE, 0xFF, ..]) return Encoding.BigEndianUnicode.GetString(bytes, 2, bytes.Length - 2);
        try
        {
            return StrictUtf8.GetString(bytes).TrimStart(ByteOrderMark);
        }
        catch (DecoderFallbackException)
        {
            fallback = true;
            return Encoding.GetEncoding(Big5CodePage).GetString(bytes);
        }
    }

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

using System.Security.Cryptography;
using System.Text.RegularExpressions;
using Aml.Core.PartiesAndLists.Retrieval;
using Aml.Infra.PartiesAndLists.Txt;
using Aml.Infra.SharedKernel.Html;
using Aml.Services.Ports;

namespace Aml.Infra.Cases.Txt;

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

    public IReadOnlyDictionary<string, string> SourceHashes { get; }

    public IReadOnlyList<string> Findings => _findings;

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
        var text = TextFiles.Decode(content, out var fallback);
        if (fallback) _findings.Add($"{EncodingFallback}:{name}");
        _exportTexts[target] = IsHtmlName(name) || LooksLikeMarkup(text)
            ? ReadOrMalformed(name, () => HtmlExport.ToExportText(text, DialectOf(Path.GetFileNameWithoutExtension(target)))).TrimStart(ByteOrderMark)
            : text;
    }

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

    internal static HtmlExport.Dialect DialectOf(string stem) => stem switch
    {
        _ when stem.StartsWith("名單資料_", StringComparison.Ordinal) => ProfileExportReader.ProfileDialect,
        "客戶-關聯人背景資料" => new(HtmlExport.PairLayout.ColonLines, false),
        _ => HtmlExport.Plain,
    };

    public bool Contains(string name) => _exportTexts.ContainsKey(name) || _attachments.ContainsKey(name);

    public string Text(string name)
    {
        if (_exportTexts.TryGetValue(name, out var text)) return text;
        using var reader = new StreamReader(new MemoryStream(_attachments[name]));
        return reader.ReadToEnd();
    }

    public string[] Lines(string name)
    {
        var lines = new List<string>();
        using var reader = new StringReader(Text(name));
        while (reader.ReadLine() is { } line) lines.Add(line);
        return [.. lines];
    }

    public IEnumerable<string> UnsupportedAttachments() =>
        _attachments.Keys.Concat(_exportTexts.Where(f => LooksLikeMarkup(f.Value)).Select(f => f.Key))
            .Where(name => name != GoldenCaseLabelFile)
            .Order(StringComparer.OrdinalIgnoreCase)
            .Select(name => $"{UnsupportedAttachment}:{name}");

    [GeneratedRegex("^(案件資訊.*|客戶-背景資料|客戶-聯絡資料|客戶-關聯人背景資料)\\.txt$")]
    private static partial Regex KnownFile();

    private static bool IsKnown(string exportName) => KnownFile().IsMatch(exportName) || ProfileFileNames.Parse(exportName) is not null;

    private static bool IsHtmlName(string path) => Path.GetExtension(path).ToLowerInvariant() is ".html" or ".htm";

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

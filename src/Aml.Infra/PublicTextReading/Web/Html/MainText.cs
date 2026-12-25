using System.Text;
using System.Text.Unicode;
using Aml.Infra.SharedKernel.Html;
using AngleSharp.Dom;
using AngleSharp.Html.Dom;
using AngleSharp.Text;

namespace Aml.Infra.PublicTextReading.Web.Html;

/// <summary>After Readability and boilerpipe (external-sources.md#main-text-of-a-web-page). Counts are summed once, bottom
/// up, so the work is linear in the page; nothing recurses, so nesting depth cannot overflow.</summary>
public static class MainText
{
    // The HTML standard asks for the meta charset within the first 1024 bytes; some pages put it a little later.
    private const int MetaWithin = 4096;

    /// <summary>Decoded by its byte order mark, else as UTF-8 where it is valid UTF-8, else by <paramref name="charset"/> (the HTTP
    /// header's) where that decodes it, else by its meta charset.</summary>
    public static PageText FromHtml(byte[] html, string? charset = null)
    {
        using var stream = new MemoryStream(html, writable: false);
        // Decoded inside Parse: its class registers the code pages, and TextEncoding looks each one up once a process, at its first use.
        return From(HtmlParse.Parse((parser, ct) => Decoded(html, Utf8.IsValid(html) ? "utf-8" : charset) is { } decoded
            ? parser.ParseDocumentAsync(decoded, ct) : parser.ParseDocumentAsync(stream, ct)));
    }

    // Servers name a charset by default. Null when it names no encoding, a single-byte one, by which any bytes decode, where the page
    // names its own, or one by which most of what is not ASCII does not decode.
    private static string? Decoded(byte[] html, string? charset)
    {
        if (charset is null || !TextEncoding.IsSupported(charset)) return null;
        var encoding = TextEncoding.Resolve(charset);
        if (encoding.IsSingleByte && Encoding.Latin1.GetString(html, 0, Math.Min(html.Length, MetaWithin)).Contains("charset", StringComparison.OrdinalIgnoreCase)) return null;
        using var reader = new StreamReader(new MemoryStream(html, writable: false), encoding, detectEncodingFromByteOrderMarks: true);
        var text = reader.ReadToEnd();
        return text.Count(c => c == Rune.ReplacementChar.Value) * 2 > text.Count(c => !char.IsAscii(c)) ? null : text;
    }

    private static PageText From(IHtmlDocument doc)
    {
        if (doc.Body is not { } body) return new PageText(TextLines.Clean(doc.Title), "");
        NestingDepth.Check(body);
        // Dates the template states are read before scripts (JSON-LD) and boilerplate are removed.
        var stated = TemplateDates.Of(doc);
        foreach (var e in body.QuerySelectorAll("*").Where(HiddenContent.Is).ToList()) e.Remove();
        var pageH1 = body.QuerySelectorAll("h1").FirstOrDefault(h => h.Closest("header,nav") is null);
        Boilerplate.Remove(body);
        var counts = ElementCounts.Sum(body);
        var main = MainContainer.Best(body, counts) ?? body;
        Boilerplate.RemoveLinkLists(main, counts);
        var title = TextLines.Clean(main.QuerySelector("h1")?.TextContent) ?? TextLines.Clean(pageH1?.TextContent) ?? TextLines.Clean(doc.Title);
        var rowRanges = new Dictionary<IHtmlTableRowElement, (int At, int Length)>();
        var text = TextLines.Of(main, rowRanges);
        var (on, source) = stated.Agreed(text);
        return new PageText(title, text, on, source, CourtTables.Rows(rowRanges, text));
    }
}

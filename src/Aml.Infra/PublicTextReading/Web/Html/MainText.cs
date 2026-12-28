using System.Text;
using System.Text.Unicode;
using Aml.Infra.SharedKernel.Html;
using AngleSharp.Dom;
using AngleSharp.Html.Dom;
using AngleSharp.Text;

namespace Aml.Infra.PublicTextReading.Web.Html;

public static class MainText
{
    private const int MetaWithin = 4096;

    public static PageText FromHtml(byte[] html, string? charset = null)
    {
        using var stream = new MemoryStream(html, writable: false);
        return From(HtmlParse.Parse((parser, ct) => Decoded(html, charset) is { } decoded ? parser.ParseDocumentAsync(decoded, ct) : parser.ParseDocumentAsync(stream, ct)));
    }

    private static string? Decoded(byte[] html, string? stated)
    {
        var charset = Utf8.IsValid(html) ? "utf-8" : stated;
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

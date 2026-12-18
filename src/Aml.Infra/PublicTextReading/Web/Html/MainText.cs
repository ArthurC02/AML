using Aml.Infra.SharedKernel.Html;
using AngleSharp.Html.Dom;

namespace Aml.Infra.PublicTextReading.Web.Html;

/// <summary>After Readability and boilerpipe (external-sources.md#main-text-of-a-web-page). Counts are summed once, bottom
/// up, so the work is linear in the page; nothing recurses, so nesting depth cannot overflow.</summary>
public static class MainText
{
    /// <summary>Its meta charset is followed.</summary>
    public static PageText FromHtml(byte[] html)
    {
        using var stream = new MemoryStream(html, writable: false);
        return From(HtmlParse.Parse((parser, ct) => parser.ParseDocumentAsync(stream, ct)));
    }

    private static PageText From(IHtmlDocument doc)
    {
        if (doc.Body is not { } body) return new PageText(TextLines.Clean(doc.Title), "");
        NestingDepth.Check(body);
        // Dates the template states are read before boilerplate is removed.
        var stated = TemplateDates.Of(doc);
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

using System.Text;
using System.Text.RegularExpressions;
using Aml.Core.PublicTextReading;
using Aml.Core.PublicTextReading.Pages;
using Aml.Core.SharedKernel;
using Aml.Infra.SharedKernel.Html;
using AngleSharp.Dom;
using AngleSharp.Html.Dom;

namespace Aml.Infra.PublicTextReading.Web;

public sealed record PageText(string? Title, string Text, PartialDate? PublishedOn = null, PublicationSource PublishedOnSource = PublicationSource.Missing,
    IReadOnlyList<DefendantRow>? TableRows = null);

/// <summary>After Readability and boilerpipe (external-sources.md#main-text-of-a-web-page). Counts are summed once, bottom
/// up, so the work is linear in the page; nothing recurses, so nesting depth cannot overflow.</summary>
public static partial class MainText
{
    private const int MinParagraph = 20;
    private const double MostOfPage = 0.5;

    /// <summary>Its meta charset is followed.</summary>
    public static PageText FromHtml(byte[] html)
    {
        using var stream = new MemoryStream(html, writable: false);
        return From(HtmlExport.Parse((parser, ct) => parser.ParseDocumentAsync(stream, ct)));
    }

    public static PageText FromHtml(string html) => From(HtmlExport.Parse((parser, ct) => parser.ParseDocumentAsync(html, ct)));

    private sealed record Counts(int Visible, int Links, int Commas)
    {
        public static Counts Of(IElement e, Dictionary<IElement, Counts> counts)
        {
            int visible = 0, links = 0, commas = 0;
            foreach (var child in e.ChildNodes)
                if (child is IText t) { visible += MainText.Visible(t.Data); commas += MainText.Commas(t.Data); }
                else if (child is IElement c && counts.TryGetValue(c, out var cc)) { visible += cc.Visible; links += cc.Links; commas += cc.Commas; }
            return new Counts(visible, e.LocalName == "a" ? visible : links, commas);
        }
    }

    private static PageText From(IHtmlDocument doc)
    {
        if (doc.Body is not { } body) return new PageText(Clean(doc.Title), "");
        HtmlExport.CheckDepth(body);
        // Dates the template states are read before boilerplate is removed.
        var (metadata, labelled) = (PublishedDates.Metadata(doc), PublishedDates.Labelled(doc));
        var (updatedMeta, updatedLabel) = (PublishedDates.Updated(doc), PublishedDates.Labelled(doc, update: true));
        var pageH1 = body.QuerySelectorAll("h1").FirstOrDefault(h => h.Closest("header,nav") is null);

        // Boilerplate is removed only while it is not most of the page: a wrapper named "no-sidebar" or a WebForms
        // <form> around everything stays.
        var counts = Count(body);
        var page = counts[body].Visible;
        bool Small(IElement e) => counts.TryGetValue(e, out var c) && c.Visible < page * MostOfPage;
        foreach (var e in body.QuerySelectorAll(string.Join(',', NeverContent)).ToList())
            if (Small(e)) e.Remove();
        foreach (var e in body.QuerySelectorAll("[class],[id]").ToList())
            if (Small(e) && NamedBoilerplate(e)) e.Remove();

        counts = Count(body);
        var main = Best(body, counts) ?? body;
        // A link list inside the main text (相關新聞, 分享, 上一則/下一則) is not text.
        foreach (var e in main.QuerySelectorAll("ul,ol,div,p,td,table,section,dl").ToList())
            if (counts.TryGetValue(e, out var c) && c.Links > 0 && LinkDensity(c) > 0.5) e.Remove();
        var title = Clean(main.QuerySelector("h1")?.TextContent) ?? Clean(pageH1?.TextContent) ?? Clean(doc.Title);
        var rowRanges = new Dictionary<IHtmlTableRowElement, (int At, int Length)>();
        var text = Lines(main, rowRanges);
        var (on, source) = PublishedDates.Agreed(metadata, Both(labelled, PublishedDates.FromText(text)),
            Both(updatedMeta, Both(updatedLabel, PublishedDates.FromText(text, update: true))));
        return new PageText(title, text, on, source, CourtRows(rowRanges, text));
    }

    // Either reader gave up (null): MISSING for both.
    private static List<PartialDate>? Both(List<PartialDate>? a, List<PartialDate>? b) => a is null || b is null ? null : [.. a, .. b];

    // Document order reversed visits every descendant before its ancestor.
    private static Dictionary<IElement, Counts> Count(IElement root)
    {
        var counts = new Dictionary<IElement, Counts>();
        foreach (var e in root.QuerySelectorAll("*").Prepend(root).Reverse()) counts[e] = Counts.Of(e, counts);
        return counts;
    }

    // Readability's scoring.
    private static IElement? Best(IElement body, Dictionary<IElement, Counts> counts)
    {
        var scores = new Dictionary<IElement, double>();
        foreach (var e in body.QuerySelectorAll("p,pre,td,li,dd,blockquote,div,span,font,section,article"))
        {
            if (OwnText(e, counts) < MinParagraph) continue;
            var c = counts[e];
            var score = 1 + c.Commas + Math.Min(c.Visible / 100, 3);
            if (e.ParentElement is { } parent) GiveScore(parent, score, scores, counts);
        }
        return scores.Count == 0 ? null : scores.MaxBy(s => s.Value * (1 - LinkDensity(counts[s.Key]))).Key;
    }

    // Not above the body: <html> has no counts.
    private static void GiveScore(IElement parent, int score, Dictionary<IElement, double> scores, Dictionary<IElement, Counts> counts)
    {
        scores[parent] = scores.GetValueOrDefault(parent) + score;
        if (parent.ParentElement is { } grand && counts.ContainsKey(grand)) scores[grand] = scores.GetValueOrDefault(grand) + score / 2.0;
    }

    // Characters written in the element itself or its inline children (text set in a div with <br>, not in <p>, counts).
    private static int OwnText(IElement e, Dictionary<IElement, Counts> counts)
    {
        var n = 0;
        foreach (var child in e.ChildNodes)
            if (child is IText t) n += Visible(t.Data);
            else if (child is IElement c && !Blocks.Contains(c.LocalName) && counts.TryGetValue(c, out var cc)) n += cc.Visible;
        return n;
    }

    private static double LinkDensity(Counts c) => c.Visible == 0 ? 1 : Math.Min(1, (double)c.Links / c.Visible);

    private static int Visible(string s)
    {
        var n = 0;
        foreach (var c in s) if (!char.IsWhiteSpace(c)) n++;
        return n;
    }

    private static int Commas(string s)
    {
        var n = 0;
        foreach (var c in s) if (c is '，' or ',' or '。' or '、' or '；') n++;
        return n;
    }

    // Whole tokens, so "shareholder" is not "share".
    internal static bool NamedBoilerplate(IElement e)
    {
        foreach (var token in Tokens().Split($"{e.ClassName} {e.Id}"))
            if (BoilerplateTokens.Contains(token)) return true;
        return false;
    }

    private static string Lines(IElement root, Dictionary<IHtmlTableRowElement, (int At, int Length)>? rowRanges = null) =>
        new TextLines(rowRanges).Read(root);

    // Walked with a stack, not recursion.
    private sealed class TextLines(Dictionary<IHtmlTableRowElement, (int At, int Length)>? rowRanges)
    {
        private readonly StringBuilder _text = new();
        private readonly StringBuilder _line = new();
        private readonly Stack<(INode Node, bool Closing)> _stack = new();

        public string Read(IElement root)
        {
            _stack.Push((root, false));
            while (_stack.TryPop(out var item))
            {
                if (item.Closing) CloseBlock(item.Node);
                else Visit(item.Node);
            }
            EndLine();
            return _text.Length == 0 ? "" : _text.ToString(0, _text.Length - 1);
        }

        private void Visit(INode node)
        {
            switch (node)
            {
                case IText t when t.ParentElement?.Closest("pre") is null:
                    _line.Append(t.Data.Replace('\n', ' ').Replace('\r', ' '));
                    break;
                case IText t:
                    var rest = t.Data.AsSpan();
                    while (rest.IndexOf('\n') is var newline && newline >= 0)
                    {
                        _line.Append(rest[..newline]);
                        EndLine();
                        rest = rest[(newline + 1)..];
                    }
                    _line.Append(rest);
                    break;
                case IElement { LocalName: "br" }: EndLine(); break;
                case IElement e:
                    if (Blocks.Contains(e.LocalName)) OpenBlock(e);
                    else if (e.LocalName is "td" or "th") _line.Append(' ');
                    for (var i = e.ChildNodes.Length - 1; i >= 0; i--) _stack.Push((e.ChildNodes[i], false));
                    break;
            }
        }

        private void OpenBlock(IElement e)
        {
            EndLine();
            if (rowRanges is not null && e is IHtmlTableRowElement row) rowRanges.Add(row, (_text.Length, 0));
            _stack.Push((e, true));
        }

        private void CloseBlock(INode node)
        {
            EndLine();
            if (rowRanges is null || node is not IHtmlTableRowElement row) return;
            var at = rowRanges[row].At;
            rowRanges[row] = (at, Math.Max(0, _text.Length - at - 1));
        }

        private void EndLine()
        {
            if (_line.Length == 0) return;
            if (Clean(_line.ToString()) is { } clean) _text.Append(clean).Append('\n');
            _line.Clear();
        }
    }

    private static string? Clean(string? s)
    {
        if (s is null) return null;
        var t = TextSpacing.CollapseLineSpaces(s);
        return t.Length == 0 ? null : t;
    }

    private static readonly string[] NeverContent =
        ["script", "style", "noscript", "iframe", "svg", "button", "input", "select", "textarea", "nav", "header", "footer", "aside", "template", "object", "embed", "map", "dialog"];

    private static readonly HashSet<string> Blocks = new(
        ["address", "article", "aside", "blockquote", "body", "caption", "center", "dd", "details", "dialog", "dir", "div", "dl", "dt", "fieldset",
         "figcaption", "figure", "footer", "form", "h1", "h2", "h3", "h4", "h5", "h6", "header", "hr", "li", "main", "menu", "nav", "ol", "p", "pre",
         "section", "summary", "table", "tbody", "tfoot", "thead", "tr", "ul"],
        StringComparer.Ordinal);

    private static readonly HashSet<string> BoilerplateTokens = new(
        ["nav", "navbar", "navigation", "menu", "submenu", "footer", "header", "sidebar", "breadcrumb", "breadcrumbs", "share", "sharing", "social",
         "cookie", "cookies", "banner", "advert", "ad", "ads", "related", "comment", "comments", "login", "search", "pager", "pagination", "toolbar",
         "skip", "copyright", "sitemap", "accesskey", "qrcode", "print", "fontsize"],
        StringComparer.OrdinalIgnoreCase);

    [GeneratedRegex(@"[\s_\-]+")]
    private static partial Regex Tokens();
}

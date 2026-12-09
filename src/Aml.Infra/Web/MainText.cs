using System.Text;
using System.Text.RegularExpressions;
using AngleSharp.Dom;
using AngleSharp.Html.Dom;
using Aml.Core.Pages;
using Aml.Core.PublicText;
using Aml.Core.Shared;
using Aml.Infra.Html;

namespace Aml.Infra.Web;

/// <summary>The readable text of a web page: its title, the main text, one paragraph per line, and the publication date it states (<see cref="PublishedDates"/>).</summary>
public sealed record PageText(string? Title, string Text, PartialDate? PublishedOn = null, PublicationSource PublishedOnSource = PublicationSource.Missing,
    IReadOnlyList<DefendantRow>? TableRows = null);

/// <summary>
/// Keeps a web page's main text and drops its menus, headers, footers, share buttons and link lists (external-sources.md#main-text-of-a-web-page).
/// After Readability (Mozilla) and boilerpipe (Kohlschütter et al. 2010): elements that never hold content are removed,
/// paragraphs score their parent and grandparent by length and punctuation, the best container less its link share is
/// the main text, and link lists inside it are dropped. Every element's text and link counts are summed once, bottom up,
/// so the work is linear in the page; nothing recurses, so nesting depth cannot overflow.
/// </summary>
public static partial class MainText
{
    private const int MinParagraph = 20;
    private const double MostOfPage = 0.5;

    /// <summary>A page as fetched: its meta charset is followed (UTF-8, Big5 …).</summary>
    public static PageText FromHtml(byte[] html)
    {
        using var stream = new MemoryStream(html, writable: false);
        return From(HtmlExport.Parse((parser, ct) => parser.ParseDocumentAsync(stream, ct)));
    }

    public static PageText FromHtml(string html) => From(HtmlExport.Parse((parser, ct) => parser.ParseDocumentAsync(html, ct)));

    private sealed record Counts(int Visible, int Links, int Commas)
    {
        // An element's counts: its own text's and its child elements' counted before it; all of its text is link text in a link.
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
        // Dates the template states are read before boilerplate is removed; the publication date's first, the update date's
        // stand in only when the page states no publication date (PublishedDates.Agreed).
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

    // Visible characters, characters inside links and commas of every element, children before parents: document order
    // reversed visits every descendant before its ancestor.
    private static Dictionary<IElement, Counts> Count(IElement root)
    {
        var counts = new Dictionary<IElement, Counts>();
        foreach (var e in root.QuerySelectorAll("*").Prepend(root).Reverse()) counts[e] = Counts.Of(e, counts);
        return counts;
    }

    // Readability's scoring: a paragraph gives 1 + its commas + its length in hundreds (at most 3) to its parent, half to its
    // grandparent; the best container keeps its score less its share of link text.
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

    // A paragraph's score to its parent, and half of it to its grandparent, not above the body: <html> has no counts.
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

    // A class or id token naming boilerplate (nav, menu, footer, share …): whole tokens, so "shareholder" is not "share".
    internal static bool NamedBoilerplate(IElement e)
    {
        foreach (var token in Tokens().Split($"{e.ClassName} {e.Id}"))
            if (BoilerplateTokens.Contains(token)) return true;
        return false;
    }

    // Text with a line break around every block element and at every <br>, a space between table cells; a line break in
    // the source is a space, except in <pre>. Walked with a stack, not recursion.
    private static string Lines(IElement root, Dictionary<IHtmlTableRowElement, (int At, int Length)>? rowRanges = null) =>
        new TextLines(rowRanges).Read(root);

    /// <summary>
    /// The text of an element as it is written, a line at a time: a line ends at every block element's start and end and at
    /// every &lt;br&gt;, and is kept cleaned when it holds anything. With row ranges, each table row's place in the text is
    /// recorded: where its first line starts, and its length up to its last line's end.
    /// </summary>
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

        // A block's start ends the line; its end is visited after its children.
        private void OpenBlock(IElement e)
        {
            EndLine();
            // Record the position in the cleaned text while visiting the actual row.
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

    // Elements that start a new line; anything else (a, span, del, ruby …) runs on in its line.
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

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

    // An element missing from the counts counts nothing.
    private readonly record struct Counts(int Visible, int Links, int Commas)
    {
        public static Counts Of(IElement e, Dictionary<IElement, Counts> counts)
        {
            var sum = default(Counts);
            foreach (var child in e.ChildNodes) sum = sum.Add(Of(child, counts));
            return e.LocalName == "a" ? sum with { Links = sum.Visible } : sum;
        }

        private static Counts Of(INode child, Dictionary<IElement, Counts> counts) => child switch
        {
            IText t => new Counts(MainText.Visible(t.Data), 0, MainText.Commas(t.Data)),
            IElement c => counts.GetValueOrDefault(c),
            _ => default,
        };

        private Counts Add(Counts other) => new(Visible + other.Visible, Links + other.Links, Commas + other.Commas);
    }

    private static PageText From(IHtmlDocument doc)
    {
        if (doc.Body is not { } body) return new PageText(Clean(doc.Title), "");
        HtmlExport.CheckDepth(body);
        // Dates the template states are read before boilerplate is removed.
        var stated = TemplateDates.Of(doc);
        var pageH1 = body.QuerySelectorAll("h1").FirstOrDefault(h => h.Closest("header,nav") is null);
        RemoveBoilerplate(body);
        var counts = Count(body);
        var main = Best(body, counts) ?? body;
        RemoveLinkLists(main, counts);
        var title = Clean(main.QuerySelector("h1")?.TextContent) ?? Clean(pageH1?.TextContent) ?? Clean(doc.Title);
        var rowRanges = new Dictionary<IHtmlTableRowElement, (int At, int Length)>();
        var text = Lines(main, rowRanges);
        var (on, source) = stated.Agreed(text);
        return new PageText(title, text, on, source, CourtRows(rowRanges, text));
    }

    private sealed record TemplateDates(List<PartialDate>? Metadata, List<PartialDate>? Labelled, List<PartialDate>? UpdatedMeta,
        List<PartialDate>? UpdatedLabel)
    {
        public static TemplateDates Of(IHtmlDocument doc) => new(PublishedDates.Metadata(doc), PublishedDates.Labelled(doc),
            PublishedDates.Updated(doc), PublishedDates.Labelled(doc, update: true));

        public (PartialDate? On, PublicationSource Source) Agreed(string text) =>
            PublishedDates.Agreed(Metadata, Both(Labelled, PublishedDates.FromText(text)),
                Both(UpdatedMeta, Both(UpdatedLabel, PublishedDates.FromText(text, update: true))));
    }

    // Either reader gave up (null): MISSING for both.
    private static List<PartialDate>? Both(List<PartialDate>? a, List<PartialDate>? b) => a is null || b is null ? null : [.. a, .. b];

    // Boilerplate is removed only while it is not most of the page: a wrapper named "no-sidebar" or a WebForms <form>
    // around everything stays.
    private static void RemoveBoilerplate(IElement body)
    {
        var counts = Count(body);
        var page = counts[body].Visible;
        foreach (var e in body.QuerySelectorAll(string.Join(',', NeverContent)).ToList()) RemoveSmall(e, counts, page);
        foreach (var e in body.QuerySelectorAll("[class],[id]").ToList()) RemoveSmallNamed(e, counts, page);
    }

    private static bool Small(IElement e, Dictionary<IElement, Counts> counts, int page) =>
        counts.TryGetValue(e, out var c) && c.Visible < page * MostOfPage;

    private static void RemoveSmall(IElement e, Dictionary<IElement, Counts> counts, int page)
    {
        if (Small(e, counts, page)) e.Remove();
    }

    private static void RemoveSmallNamed(IElement e, Dictionary<IElement, Counts> counts, int page)
    {
        if (Small(e, counts, page) && NamedBoilerplate(e)) e.Remove();
    }

    // A link list inside the main text (相關新聞, 分享, 上一則/下一則) is not text.
    private static void RemoveLinkLists(IElement main, Dictionary<IElement, Counts> counts)
    {
        foreach (var e in main.QuerySelectorAll("ul,ol,div,p,td,table,section,dl").ToList()) RemoveLinkList(e, counts);
    }

    private static void RemoveLinkList(IElement e, Dictionary<IElement, Counts> counts)
    {
        if (counts.TryGetValue(e, out var c) && c.Links > 0 && LinkDensity(c) > 0.5) e.Remove();
    }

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
        foreach (var e in body.QuerySelectorAll("p,pre,td,li,dd,blockquote,div,span,font,section,article")) ScoreParagraph(e, scores, counts);
        return scores.Count == 0 ? null : scores.MaxBy(s => s.Value * (1 - LinkDensity(counts[s.Key]))).Key;
    }

    private static void ScoreParagraph(IElement e, Dictionary<IElement, double> scores, Dictionary<IElement, Counts> counts)
    {
        if (OwnText(e, counts) < MinParagraph || e.ParentElement is not { } parent) return;
        var c = counts[e];
        GiveScore(parent, 1 + c.Commas + Math.Min(c.Visible / 100, 3), scores, counts);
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
        foreach (var child in e.ChildNodes) n += InlineVisible(child, counts);
        return n;
    }

    private static int InlineVisible(INode child, Dictionary<IElement, Counts> counts) => child switch
    {
        IText t => Visible(t.Data),
        IElement c when !Blocks.Contains(c.LocalName) => counts.GetValueOrDefault(c).Visible,
        _ => 0,
    };

    private static double LinkDensity(Counts c) => c.Visible == 0 ? 1 : Math.Min(1, (double)c.Links / c.Visible);

    private static int Visible(string s)
    {
        var n = 0;
        foreach (var c in s) n += char.IsWhiteSpace(c) ? 0 : 1;
        return n;
    }

    private static int Commas(string s)
    {
        var n = 0;
        foreach (var c in s) n += c is '，' or ',' or '。' or '、' or '；' ? 1 : 0;
        return n;
    }

    // Whole tokens, so "shareholder" is not "share".
    internal static bool NamedBoilerplate(IElement e)
    {
        var tokens = Tokens().Split($"{e.ClassName} {e.Id}");
        var i = 0;
        while (i < tokens.Length && !BoilerplateTokens.Contains(tokens[i])) i++;
        return i < tokens.Length;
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
            while (_stack.TryPop(out var item)) Visit(item.Node, item.Closing);
            EndLine();
            return _text.Length == 0 ? "" : _text.ToString(0, _text.Length - 1);
        }

        private void Visit(INode node, bool closing)
        {
            if (closing)
            {
                CloseBlock(node);
                return;
            }
            switch (node)
            {
                case IText t when t.ParentElement?.Closest("pre") is null:
                    _line.Append(t.Data.Replace('\n', ' ').Replace('\r', ' '));
                    break;
                case IText t:
                    AppendPreformatted(t.Data);
                    break;
                case IElement { LocalName: "br" }: EndLine(); break;
                case IElement e:
                    Enter(e);
                    break;
            }
        }

        private void AppendPreformatted(string data)
        {
            var rest = data.AsSpan();
            while (rest.IndexOf('\n') is var newline && newline >= 0)
            {
                _line.Append(rest[..newline]);
                EndLine();
                rest = rest[(newline + 1)..];
            }
            _line.Append(rest);
        }

        private void Enter(IElement e)
        {
            if (Blocks.Contains(e.LocalName)) OpenBlock(e);
            else if (e.LocalName is "td" or "th") _line.Append(' ');
            for (var i = e.ChildNodes.Length - 1; i >= 0; i--) _stack.Push((e.ChildNodes[i], false));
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

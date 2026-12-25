using System.Text.RegularExpressions;
using AngleSharp.Dom;

namespace Aml.Infra.PublicTextReading.Web.Html;

/// <summary>What a page holds that is not its text: elements that never hold content, elements named as boilerplate, and
/// link lists (external-sources.md#main-text-of-a-web-page).</summary>
internal static partial class Boilerplate
{
    private const double MostOfPage = 0.5;

    // A large element may be a wrapper around the page (named "no-sidebar", say): LargeBoilerplate tells which goes.
    public static void Remove(IElement body)
    {
        var counts = LargeBoilerplate.RemoveOthersText(body);
        var page = counts[body].Visible;
        foreach (var e in body.QuerySelectorAll(string.Join(',', NeverContent)).Where(e => Small(e, counts, page)).ToList()) RemoveKeepingLead(e, counts);
        foreach (var e in body.QuerySelectorAll("[class],[id]").Where(e => Small(e, counts, page) && Named(e)).ToList()) RemoveKeepingLead(e, counts);
    }

    public static bool Small(IElement e, Dictionary<IElement, ElementCounts> counts, int page) =>
        counts.TryGetValue(e, out var c) && c.Visible < page * MostOfPage;

    // An article's own header may hold its lead paragraph.
    private static void RemoveKeepingLead(IElement e, Dictionary<IElement, ElementCounts> counts)
    {
        var lead = IsArticleHeader(e) ? MainContainer.Paragraphs(e, counts).Where(p => p.LocalName == "p").ToArray<INode>() : [];
        if (lead.Length > 0) e.Before(lead);
        e.Remove();
    }

    /// <summary>An element that is never the wrapper around the article, however much text it holds: one that never holds content,
    /// or a block named as comments or related articles.</summary>
    public static bool IsOthersText(IElement e) => !IsArticleHeader(e)
        && (NeverContent.Contains(e.LocalName) || (TextLines.Blocks.Contains(e.LocalName) && NamedAsOthers(e)));

    /// <summary>Named as comments or related articles.</summary>
    public static bool NamedAsOthers(IElement e) => Names(e).Any(OthersTokens.Contains);

    /// <summary>A header inside an article or the main element, named as nothing else, is the article's own.</summary>
    public static bool IsArticleHeader(IElement e) => (e.LocalName == HeaderName || Named(e))
        && Names(e).All(n => n.Equals(HeaderName, StringComparison.OrdinalIgnoreCase)) && e.ParentElement?.Closest("article,main") is not null;

    // A link list inside the main text (相關新聞, 分享, 上一則/下一則) is not text.
    public static void RemoveLinkLists(IElement main, Dictionary<IElement, ElementCounts> counts)
    {
        foreach (var e in main.QuerySelectorAll("ul,ol,div,p,td,table,section,dl").ToList()) RemoveLinkList(e, counts);
    }

    private static void RemoveLinkList(IElement e, Dictionary<IElement, ElementCounts> counts)
    {
        if (counts.TryGetValue(e, out var c) && c.Links > 0 && c.LinkDensity > 0.5) e.Remove();
    }

    // Whole tokens, so "shareholder" is not "share".
    public static bool Named(IElement e) => Names(e).Any();

    private static IEnumerable<string> Names(IElement e) => Tokens().Split($"{e.ClassName} {e.Id}").Where(BoilerplateTokens.Contains);

    private const string HeaderName = "header";

    private static readonly HashSet<string> OthersTokens = new(["comment", "comments", "related"], StringComparer.OrdinalIgnoreCase);

    private static readonly string[] NeverContent =
        ["iframe", "svg", "input", "select", "textarea", "nav", "header", "footer", "aside", "object", "embed", "map", "dialog"];

    private static readonly HashSet<string> BoilerplateTokens = new(
        ["nav", "navbar", "navigation", "menu", "submenu", "footer", "header", "sidebar", "breadcrumb", "breadcrumbs", "share", "sharing", "social",
         "cookie", "cookies", "banner", "advert", "ad", "ads", "related", "comment", "comments", "login", "search", "pager", "pagination", "toolbar",
         "skip", "copyright", "sitemap", "accesskey", "qrcode", "print", "fontsize"],
        StringComparer.OrdinalIgnoreCase);

    [GeneratedRegex(@"[\s_\-]+")]
    private static partial Regex Tokens();
}

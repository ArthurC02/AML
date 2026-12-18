using System.Text.RegularExpressions;
using AngleSharp.Dom;

namespace Aml.Infra.PublicTextReading.Web.Html;

/// <summary>What a page holds that is not its text: elements that never hold content, elements named as boilerplate, and
/// link lists (external-sources.md#main-text-of-a-web-page).</summary>
internal static partial class Boilerplate
{
    private const double MostOfPage = 0.5;

    // Boilerplate is removed only while it is not most of the page: a wrapper named "no-sidebar" or a WebForms <form>
    // around everything stays.
    public static void Remove(IElement body)
    {
        var counts = ElementCounts.Sum(body);
        var page = counts[body].Visible;
        foreach (var e in body.QuerySelectorAll(string.Join(',', NeverContent)).ToList()) RemoveSmall(e, counts, page);
        foreach (var e in body.QuerySelectorAll("[class],[id]").ToList()) RemoveSmallNamed(e, counts, page);
    }

    private static bool Small(IElement e, Dictionary<IElement, ElementCounts> counts, int page) =>
        counts.TryGetValue(e, out var c) && c.Visible < page * MostOfPage;

    private static void RemoveSmall(IElement e, Dictionary<IElement, ElementCounts> counts, int page)
    {
        if (Small(e, counts, page)) e.Remove();
    }

    private static void RemoveSmallNamed(IElement e, Dictionary<IElement, ElementCounts> counts, int page)
    {
        if (Small(e, counts, page) && Named(e)) e.Remove();
    }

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
    public static bool Named(IElement e)
    {
        var tokens = Tokens().Split($"{e.ClassName} {e.Id}");
        var i = 0;
        while (i < tokens.Length && !BoilerplateTokens.Contains(tokens[i])) i++;
        return i < tokens.Length;
    }

    private static readonly string[] NeverContent =
        ["script", "style", "noscript", "iframe", "svg", "button", "input", "select", "textarea", "nav", "header", "footer", "aside", "template", "object", "embed", "map", "dialog"];

    private static readonly HashSet<string> BoilerplateTokens = new(
        ["nav", "navbar", "navigation", "menu", "submenu", "footer", "header", "sidebar", "breadcrumb", "breadcrumbs", "share", "sharing", "social",
         "cookie", "cookies", "banner", "advert", "ad", "ads", "related", "comment", "comments", "login", "search", "pager", "pagination", "toolbar",
         "skip", "copyright", "sitemap", "accesskey", "qrcode", "print", "fontsize"],
        StringComparer.OrdinalIgnoreCase);

    [GeneratedRegex(@"[\s_\-]+")]
    private static partial Regex Tokens();
}

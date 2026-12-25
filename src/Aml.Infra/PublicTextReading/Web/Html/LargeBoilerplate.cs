using AngleSharp.Dom;

namespace Aml.Infra.PublicTextReading.Web.Html;

/// <summary>Boilerplate holding half the page's text or more: the wrapper around the article, which stays, or a block beside a
/// shorter article, which would replace it (external-sources.md#main-text-of-a-web-page).</summary>
internal static class LargeBoilerplate
{
    // Each removal takes half the page's text at least, so the page is counted again only a few times.
    public static Dictionary<IElement, ElementCounts> RemoveOthersText(IElement body)
    {
        var counts = ElementCounts.Sum(body);
        while (OthersText(body, counts) is { } block)
        {
            block.Remove();
            counts = ElementCounts.Sum(body);
        }
        return counts;
    }

    private static IElement? OthersText(IElement body, Dictionary<IElement, ElementCounts> counts)
    {
        var paragraphs = MainContainer.Paragraphs(body, counts);
        if (paragraphs.Count == 0) return null;
        var headed = WithAncestors(body.QuerySelectorAll("main,h1"));
        var page = counts[body].Visible;
        // An element holding the first and the last paragraph holds them all.
        return body.QuerySelectorAll("*").FirstOrDefault(e => !Boilerplate.Small(e, counts, page) && Boilerplate.IsOthersText(e) && !headed.Contains(e)
            && !(e.Contains(paragraphs[0]) && e.Contains(paragraphs[^1])));
    }

    // Each element is added once, so the work is linear.
    private static HashSet<IElement> WithAncestors(IEnumerable<IElement> elements)
    {
        var all = new HashSet<IElement>();
        foreach (var e in elements) AddUp(all, e);
        return all;
    }

    private static void AddUp(HashSet<IElement> all, IElement element)
    {
        for (var at = element; at is not null && all.Add(at); at = at.ParentElement) { }
    }
}

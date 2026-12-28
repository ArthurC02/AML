using AngleSharp.Dom;

namespace Aml.Infra.PublicTextReading.Web.Html;

internal static class LargeBoilerplate
{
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
        var headed = new HashSet<IElement>();
        foreach (var e in body.QuerySelectorAll("main,h1")) headed.UnionWith(e.GetInclusiveAncestors().OfType<IElement>().TakeWhile(a => !headed.Contains(a)));
        var page = counts[body].Visible;
        return body.QuerySelectorAll("*").FirstOrDefault(e => !Boilerplate.Small(e, counts, page) && Boilerplate.IsOthersText(e) && !headed.Contains(e)
            && !(e.Contains(paragraphs[0]) && e.Contains(paragraphs[^1])));
    }
}

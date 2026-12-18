using AngleSharp.Dom;

namespace Aml.Infra.PublicTextReading.Web.Html;

// An element missing from the counts counts nothing.
internal readonly record struct ElementCounts(int Visible, int Links, int Commas)
{
    // Document order reversed visits every descendant before its ancestor.
    public static Dictionary<IElement, ElementCounts> Sum(IElement root)
    {
        var counts = new Dictionary<IElement, ElementCounts>();
        foreach (var e in root.QuerySelectorAll("*").Prepend(root).Reverse()) counts[e] = Of(e, counts);
        return counts;
    }

    public static ElementCounts Of(IElement e, Dictionary<IElement, ElementCounts> counts)
    {
        var sum = default(ElementCounts);
        foreach (var child in e.ChildNodes) sum = sum.Add(Of(child, counts));
        return e.LocalName == "a" ? sum with { Links = sum.Visible } : sum;
    }

    private static ElementCounts Of(INode child, Dictionary<IElement, ElementCounts> counts) => child switch
    {
        IText t => new ElementCounts(VisibleIn(t.Data), 0, CommasIn(t.Data)),
        IElement c => counts.GetValueOrDefault(c),
        _ => default,
    };

    private ElementCounts Add(ElementCounts other) => new(Visible + other.Visible, Links + other.Links, Commas + other.Commas);

    public double LinkDensity => Visible == 0 ? 1 : Math.Min(1, (double)Links / Visible);

    public static int VisibleIn(string s)
    {
        var n = 0;
        foreach (var c in s) n += char.IsWhiteSpace(c) ? 0 : 1;
        return n;
    }

    private static int CommasIn(string s)
    {
        var n = 0;
        foreach (var c in s) n += c is '，' or ',' or '。' or '、' or '；' ? 1 : 0;
        return n;
    }
}

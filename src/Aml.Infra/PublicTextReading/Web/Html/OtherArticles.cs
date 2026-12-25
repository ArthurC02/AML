using AngleSharp.Dom;

namespace Aml.Infra.PublicTextReading.Web.Html;

/// <summary>Where a date is another article's: a list, sidebar, menu, footer, link, boilerplate-named container or another
/// article's card (external-sources.md#publication-date). Worked out once for the page, so asking of an element is constant.</summary>
internal sealed class OtherArticles
{
    [Flags]
    private enum Heading { None = 0, Plain = 1, Link = 2, PlainH1 = 4 }

    private readonly Dictionary<IElement, Heading> _headed = [];
    private readonly HashSet<IElement> _boilerplate = [];
    private readonly HashSet<IElement> _others = [];
    private readonly HashSet<IElement> _cards = [];

    public OtherArticles(IElement? body)
    {
        if (body is null) return;
        var onlyH1 = body.QuerySelectorAll("h1") is [var h1] ? h1 : null;
        foreach (var h in body.QuerySelectorAll("h1,h2,h3,h4,h5,h6")) MarkHolders(h.ParentElement, KindOf(h, onlyH1));
        // Document order visits every element after its parent. The body itself is around every article, whatever its name.
        MarkCard(body);
        foreach (var e in body.QuerySelectorAll("*")) Mark(e);
    }

    public bool HoldLabel(IElement e) => _boilerplate.Contains(e) || _cards.Contains(e);

    /// <summary>Narrower than a label's: themes link the article's own time to it, or put it in a block named header or print.</summary>
    public bool HoldTime(IElement e) => _others.Contains(e) || _cards.Contains(e);

    private void Mark(IElement e)
    {
        MarkCard(e);
        if (Contains(_boilerplate, e.ParentElement) || IsBoilerplate(e)) _boilerplate.Add(e);
        if (Contains(_others, e.ParentElement) || e.LocalName is "li" or "aside" or "nav" or "footer" || Boilerplate.NamedAsOthers(e)) _others.Add(e);
    }

    // Another article's card (最新消息, 延伸閱讀), whatever it is named: the nearest block holding a heading holds only link headings.
    private void MarkCard(IElement e)
    {
        if (_headed.TryGetValue(e, out var held) ? held == Heading.Link : Contains(_cards, e.ParentElement)) _cards.Add(e);
    }

    // A named element around the page's own headline is a wrapper or the article's header.
    private bool IsBoilerplate(IElement e) =>
        e.LocalName is "a" or "li" or "aside" or "nav" or "footer" or "script" or "style" or "template" or "noscript"
        || (Boilerplate.Named(e) && !_headed.GetValueOrDefault(e).HasFlag(Heading.PlainH1) && !Boilerplate.IsArticleHeader(e));

    private static bool Contains(HashSet<IElement> set, IElement? parent) => parent is not null && set.Contains(parent);

    // A link heading is another article's, but for the page's only h1: a theme may link a title to its own page.
    private static Heading KindOf(IElement h, IElement? onlyH1) =>
        h.Closest("a[href]") is not null || h.QuerySelector("a[href]") is not null ? (h == onlyH1 ? Heading.Plain : Heading.Link)
        : h.LocalName == "h1" ? Heading.Plain | Heading.PlainH1 : Heading.Plain;

    // Each element is marked at most once per kind, so the work is linear.
    private void MarkHolders(IElement? from, Heading kind)
    {
        for (var at = from; at is not null && !_headed.GetValueOrDefault(at).HasFlag(kind); at = at.ParentElement)
            _headed[at] = _headed.GetValueOrDefault(at) | kind;
    }
}

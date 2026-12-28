using AngleSharp.Dom;

namespace Aml.Infra.PublicTextReading.Web.Html;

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
        MarkCard(body);
        foreach (var e in body.QuerySelectorAll("*")) Mark(e);
    }

    public bool HoldLabel(IElement e) => _boilerplate.Contains(e) || _cards.Contains(e);

    public bool HoldTime(IElement e) => _others.Contains(e) || _cards.Contains(e);

    private void Mark(IElement e)
    {
        MarkCard(e);
        if (Contains(_boilerplate, e.ParentElement) || IsBoilerplate(e)) _boilerplate.Add(e);
        if (Contains(_others, e.ParentElement) || e.LocalName is "li" or "aside" or "nav" or "footer" || Boilerplate.NamedAsOthers(e)) _others.Add(e);
    }

    private void MarkCard(IElement e)
    {
        if (_headed.TryGetValue(e, out var held) ? held == Heading.Link : Contains(_cards, e.ParentElement)) _cards.Add(e);
    }

    private bool IsBoilerplate(IElement e) =>
        e.LocalName is "a" or "li" or "aside" or "nav" or "footer" or "script" or "style" or "template" or "noscript"
        || (Boilerplate.Named(e) && !_headed.GetValueOrDefault(e).HasFlag(Heading.PlainH1) && !Boilerplate.IsArticleHeader(e));

    private static bool Contains(HashSet<IElement> set, IElement? parent) => parent is not null && set.Contains(parent);

    private static Heading KindOf(IElement h, IElement? onlyH1)
    {
        if (h.Closest("a[href]") is not null || h.QuerySelector("a[href]") is not null) return h == onlyH1 ? Heading.Plain : Heading.Link;
        return h.LocalName == "h1" ? Heading.Plain | Heading.PlainH1 : Heading.Plain;
    }

    private void MarkHolders(IElement? from, Heading kind)
    {
        for (var at = from; at is not null && !_headed.GetValueOrDefault(at).HasFlag(kind); at = at.ParentElement)
            _headed[at] = _headed.GetValueOrDefault(at) | kind;
    }
}

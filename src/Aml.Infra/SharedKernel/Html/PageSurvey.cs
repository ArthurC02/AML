using AngleSharp.Dom;
using AngleSharp.Html.Dom;

namespace Aml.Infra.SharedKernel.Html;

internal sealed class PageSurvey
{
    private readonly HashSet<IElement> _holdsHeading = [];
    private readonly HashSet<IElement> _holdsTableOrList = [];
    private readonly Dictionary<IHtmlLabelElement, IElement?> _controlOf = [];
    private readonly Dictionary<IElement, IHtmlLabelElement> _labelOf = [];

    public PageSurvey(IHtmlDocument doc)
    {
        var byId = new Dictionary<string, IElement>(StringComparer.Ordinal);
        foreach (var e in doc.All) AddId(byId, e);
        foreach (var e in doc.All) Mark(e, byId);
    }

    public bool HoldsStructure(IElement e) => _holdsHeading.Contains(e) || HoldsTableOrList(e);

    public bool HoldsTableOrList(IElement e) => _holdsTableOrList.Contains(e);

    public IElement? ControlOf(IHtmlLabelElement label) => _controlOf.GetValueOrDefault(label);

    public IHtmlLabelElement? LabelOf(IElement control) => _labelOf.GetValueOrDefault(control);

    public static bool IsHeading(IElement e) => e.LocalName is "h1" or "h2" or "h3" or "h4" or "h5" or "h6";

    private static void AddId(Dictionary<string, IElement> byId, IElement e)
    {
        if (e.Id is { Length: > 0 } id) byId.TryAdd(id, e);
    }

    private void Mark(IElement e, Dictionary<string, IElement> byId)
    {
        if (IsHeading(e)) MarkHolders(_holdsHeading, e);
        if (e is IHtmlTableElement || (e.LocalName == "dl" && e.ParentElement?.Closest("dl") is null)) MarkHolders(_holdsTableOrList, e);
        if (e is IHtmlLabelElement label) Link(label, byId);
    }

    private static void MarkHolders(HashSet<IElement> holders, IElement held)
    {
        if (HiddenContent.Is(held)) return;
        for (var up = held.ParentElement; up is not null && !HiddenContent.Is(up) && holders.Add(up); up = up.ParentElement) { }
    }

    private void Link(IHtmlLabelElement label, Dictionary<string, IElement> byId)
    {
        var control = (label.HtmlFor is { Length: > 0 } f && byId.GetValueOrDefault(f) is { } target && IsLabelable(target) ? target : null)
            ?? label.QuerySelector("input");
        _controlOf[label] = control;
        if (control is not null) _labelOf.TryAdd(control, label);
    }

    private static bool IsLabelable(IElement e) => e is IHtmlInputElement or IHtmlSelectElement or IHtmlTextAreaElement or IHtmlButtonElement
        || e.LocalName is "meter" or "output" or "progress";
}

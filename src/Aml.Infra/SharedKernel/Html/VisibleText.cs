using System.Text;
using Aml.Core.SharedKernel.TextCleaning;
using AngleSharp.Dom;
using AngleSharp.Html.Dom;

namespace Aml.Infra.SharedKernel.Html;

internal sealed class VisibleText(PageSurvey survey)
{
    public string Value(IElement cell) => TextSpacing.CollapseWhiteSpace(Of(cell));

    public string Of(IElement element)
    {
        var sb = new StringBuilder();
        Append(element, sb, false);
        return sb.ToString();
    }

    private void Append(INode node, StringBuilder sb, bool insideChoiceControlLabel)
    {
        switch (node)
        {
            case IText t when !insideChoiceControlLabel:
                sb.Append(t.Text);
                return;
            case IText:
                return;
            case IElement e when HiddenContent.Is(e):
                return;
            case IElement { LocalName: "br" }:
                sb.Append('\n');
                return;
            case IHtmlInputElement { Type: "checkbox" } box:
                sb.Append(box.IsChecked ? " 是 " : " 否 ");
                return;
            case IHtmlInputElement { Type: "radio", IsChecked: true } radio:
                sb.Append(' ').Append(survey.LabelOf(radio)?.TextContent.Trim() is { Length: > 0 } l ? l : radio.Value).Append(' ');
                return;
            case IHtmlInputElement { Type: "radio" }:
                return;
            case IHtmlInputElement input:
                sb.Append(' ').Append(input.Value).Append(' ');
                return;
            case IHtmlSelectElement select:
                sb.Append(' ').Append(string.Join(", ", select.Options.Where(o => o.IsSelected).Select(o => TextSpacing.CollapseWhiteSpace(o.Text)))).Append(' ');
                return;
            case IHtmlTextAreaElement area:
                sb.Append(' ').Append(area.Value).Append(' ');
                return;
            case IHtmlLabelElement label when survey.ControlOf(label) is IHtmlInputElement { Type: "checkbox" or "radio" }:
                AppendChildren(label, sb, true);
                return;
            case IElement e:
                AppendElement(e, sb, insideChoiceControlLabel);
                return;
        }
    }

    private void AppendElement(IElement e, StringBuilder sb, bool insideChoiceControlLabel)
    {
        var block = BlockElements.Contains(e.LocalName);
        if (block) sb.Append('\n');
        AppendChildren(e, sb, insideChoiceControlLabel);
        if (block) sb.Append('\n');
    }

    private void AppendChildren(INode node, StringBuilder sb, bool insideChoiceControlLabel)
    {
        foreach (var child in node.ChildNodes) Append(child, sb, insideChoiceControlLabel);
    }

    private static readonly HashSet<string> BlockElements =
    [
        "address", "article", "aside", "blockquote", "caption", "dd", "div", "dl", "dt", "fieldset", "figcaption", "figure",
        "footer", "form", "h1", "h2", "h3", "h4", "h5", "h6", "header", "hr", "li", "main", "nav", "ol", "p", "pre", "section",
        "table", "td", "th", "tr", "ul",
    ];
}

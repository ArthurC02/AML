using Aml.Core.SharedKernel.TextCleaning;
using AngleSharp.Dom;
using AngleSharp.Html.Dom;

namespace Aml.Infra.SharedKernel.Html;

internal sealed class ExportWalk
{
    private readonly ExportLines _lines;
    private readonly PageSurvey _survey;
    private readonly VisibleText _text;
    private readonly TableGrid _grid;

    public ExportWalk(IHtmlDocument doc, HtmlExport.Dialect dialect)
    {
        _lines = new ExportLines(dialect);
        _survey = new PageSurvey(doc);
        _text = new VisibleText(_survey);
        _grid = new TableGrid(_text);
    }

    public string Read(INode root)
    {
        Walk(root, null);
        return _lines.ToString();
    }

    private void Walk(INode node, string? heading)
    {
        foreach (var child in node.ChildNodes) heading = Visit(child, heading);
    }

    // The heading that stands over the next sibling.
    private string? Visit(INode child, string? heading)
    {
        switch (child)
        {
            case IElement e when HiddenContent.Is(e):
                return heading;
            case IHtmlTableElement table:
                Table(table, table.Caption is { } caption && _text.Value(caption) is { Length: > 0 } c ? c : heading);
                return null;
            case IElement e when PageSurvey.IsHeading(e):
                return Heading(e);
            case IElement e when _survey.HoldsTableOrHeading(e):
                Walk(e, heading);
                return heading;
            case IElement e when e.LocalName == "dl":
                DescriptionList(e);
                return heading;
            case IElement e:
                _lines.AddRange(_text.Of(e).Split('\n').Select(TextSpacing.CollapseWhiteSpace).Where(l => l.Length > 0));
                return heading;
            case IText t when TextSpacing.CollapseWhiteSpace(t.Text) is { Length: > 0 } text:
                _lines.Add(text);
                return heading;
            default:
                return heading;
        }
    }

    private string Heading(IElement e)
    {
        var heading = _text.Value(e);
        _lines.Heading(heading);
        return heading;
    }

    private void DescriptionList(IElement dl)
    {
        foreach (var dt in dl.Children.Where(x => x.LocalName == "dt" && !HiddenContent.Is(x)))
            _lines.Pair(_text.Value(dt), dt.NextElementSibling is { LocalName: "dd" } dd ? _text.Value(dd) : "");
    }

    private void Table(IHtmlTableElement table, string? heading) => _lines.Table(_grid.Of(table), heading);
}

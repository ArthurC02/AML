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
    private int _tables;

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

    private string? Visit(INode child, string? heading)
    {
        if (child is IElement e) return HiddenContent.Is(e) ? heading : VisitShown(e, heading);
        if (child is IText t && TextSpacing.CollapseWhiteSpace(t.Text) is { Length: > 0 } text) _lines.Add(text);
        return heading;
    }

    private string? VisitShown(IElement shown, string? heading)
    {
        switch (shown)
        {
            case IHtmlTableElement table:
                Table(table, table.Caption is { } caption && _text.Value(caption) is { Length: > 0 } c ? c : heading);
                return null;
            case var e when PageSurvey.IsHeading(e):
                return Heading(e);
            case var e when _survey.HoldsStructure(e):
                Walk(e, heading);
                return heading;
            case { LocalName: "dl" }:
                DescriptionList(shown);
                return heading;
            default:
                _lines.AddRange(_text.Of(shown).Split('\n').Select(TextSpacing.CollapseWhiteSpace).Where(l => l.Length > 0));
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
        var items = Shown(dl.Children).SelectMany(e => e.LocalName == "div" ? Shown(e.Children) : [e]);
        foreach (var dt in items.Where(e => e.LocalName == "dt"))
            _lines.Pair(_text.Value(dt), string.Join(' ', Shown(Definitions(dt)).Select(_text.Value)));
    }

    private static IEnumerable<IElement> Shown(IEnumerable<IElement> elements) => elements.Where(e => !HiddenContent.Is(e));

    private static IEnumerable<IElement> Definitions(IElement dt)
    {
        for (var dd = dt.NextElementSibling; dd is { LocalName: "dd" }; dd = dd.NextElementSibling) yield return dd;
    }

    private void Table(IHtmlTableElement table, string? heading)
    {
        var values = new List<IHtmlTableRowElement>();
        var laysOutThePage = false;
        foreach (var row in table.Rows.Where(IsShown)) laysOutThePage |= ReadLayoutRow(row, values, ref heading);
        if (values.Count > 0 || !laysOutThePage) WriteTable(values, heading);
    }

    private void WriteTable(List<IHtmlTableRowElement> rows, string? heading)
    {
        _lines.Table(_grid.Of(rows), heading);
        _tables++;
    }

    private bool ReadLayoutRow(IHtmlTableRowElement row, List<IHtmlTableRowElement> values, ref string? heading)
    {
        if (!row.Cells.Any(_survey.HoldsTableOrList))
        {
            values.Add(row);
            return false;
        }
        if (values.Count > 0)
        {
            WriteTable(values, heading);
            heading = null;
        }
        values.Clear();
        foreach (var cell in row.Cells) heading = ReadCell(cell, heading);
        return true;
    }

    private string? ReadCell(IHtmlTableCellElement cell, string? heading)
    {
        var written = _tables;
        Visit(cell, heading);
        return _tables > written ? null : heading;
    }

    private static bool IsShown(IHtmlTableRowElement e) => !HiddenContent.Is(e) && e.ParentElement is { } parent && !HiddenContent.Is(parent);
}

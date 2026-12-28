using System.Globalization;
using System.Xml;
using System.Xml.Linq;
using static Aml.Infra.Cases.Report.Xlsx.OpenXml;

namespace Aml.Infra.Cases.Report.Xlsx;

internal static class ReviewSheetPart
{
    private const double BlankRowHeight = 15.75;

    public static void Write(XmlWriter x, ReviewSheet sheet, bool selected)
    {
        var merged = sheet.Rows.Where(row => row.Merged).Select(row => Element("mergeCell", Value("ref", $"A{row.Number}:E{row.Number}"))).ToArray();
        x.WriteStartElement("worksheet", Main);
        View(sheet, selected).WriteTo(x);
        Element("sheetFormatPr", Value("defaultRowHeight", BlankRowHeight)).WriteTo(x);
        Element("cols", [.. sheet.Columns.Select(Column)]).WriteTo(x);
        x.WriteStartElement("sheetData", Main);
        foreach (var row in sheet.Rows) Row(x, row);
        x.WriteEndElement();
        Element("mergeCells", [Value("count", merged.Length), .. merged]).WriteTo(x);
        if (sheet.Rules.Count > 0) Element("dataValidations", [Value("count", sheet.Rules.Count), .. sheet.Rules.Select(Rule)]).WriteTo(x);
        Element("pageSetup", Value("orientation", "landscape")).WriteTo(x);
        x.WriteEndElement();
    }

    private static XElement View(ReviewSheet sheet, bool selected)
    {
        var pane = sheet.FrozenColumns > 0 ? "bottomRight" : "bottomLeft";
        var corner = $"{SheetCell.Letter(sheet.FrozenColumns)}{sheet.FrozenRows + 1}";
        return Element("sheetViews", Element("sheetView",
            Value("showGridLines", 0), Value("tabSelected", selected ? 1 : 0), Value("workbookViewId", 0),
            Element("pane", [.. sheet.FrozenColumns > 0 ? [Value("xSplit", sheet.FrozenColumns)] : Array.Empty<XObject>(),
                Value("ySplit", sheet.FrozenRows), Value("topLeftCell", corner), Value("activePane", pane), Value("state", "frozen")]),
            Element("selection", Value("pane", pane), Value("activeCell", corner), Value("sqref", corner))));
    }

    private static XElement Column(ColumnWidth column) => Element("col",
        [Value("min", column.First), Value("max", column.Last), Value("width", column.Width), .. column.Hidden ? [Value("hidden", 1)] : Array.Empty<XObject>(), Value("customWidth", 1)]);

    private static XElement Rule(CellRule rule) => Element("dataValidation",
        [Value("type", rule.Type), Value("allowBlank", 1), Value("showErrorMessage", 1), Value("sqref", rule.Ranges),
         Element("formula1", new XText(rule.From)), .. rule.To is { } to ? [Element("formula2", new XText(to))] : Array.Empty<XObject>()]);

    private static void Row(XmlWriter x, SheetRow row)
    {
        var number = Text(row.Number);
        x.WriteStartElement("row", Main);
        x.WriteAttributeString("r", number);
        if (row.Height is { } height)
        {
            x.WriteAttributeString("ht", Text(height));
            x.WriteAttributeString("customHeight", "1");
        }
        foreach (var cell in row.Cells)
        {
            x.WriteStartElement("c", Main);
            x.WriteAttributeString("r", cell.Column + number);
            Cell(x, cell);
            x.WriteEndElement();
        }
        x.WriteEndElement();
    }

    private static void Cell(XmlWriter x, SheetCell cell)
    {
        if (cell.Value is string text)
        {
            InlineString.Write(x, text, (int)cell.Style);
            return;
        }
        x.WriteAttributeString("s", Text((int)cell.Style));
        if (cell.Value is Formula formula) WriteFormula(x, formula);
        else if (cell.Value is { } number) x.WriteElementString("v", Main, Text(number));
    }

    private static void WriteFormula(XmlWriter x, Formula formula)
    {
        if (formula.Cached is string) x.WriteAttributeString("t", "str");
        x.WriteElementString("f", Main, formula.Text);
        x.WriteElementString("v", Main, Text(formula.Cached));
    }

    private static string Text(object value) => Convert.ToString(value, CultureInfo.InvariantCulture)!;
}

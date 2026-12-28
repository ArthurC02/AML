using System.Globalization;
using System.Xml;
using System.Xml.Linq;
using Aml.Core.Cases.Report;
using static Aml.Infra.Cases.Report.Xlsx.OpenXml;

namespace Aml.Infra.Cases.Report.Xlsx;

internal static class WorksheetPart
{
    public static void Write(XmlWriter x, ReportTable table, bool selected)
    {
        var range = CellReference.Range(table);
        x.WriteStartElement("worksheet", Main);
        Element("dimension", Value("ref", range)).WriteTo(x);
        FrozenHeaderView(selected).WriteTo(x);
        Element("cols", [.. table.Columns.Select((_, c) => Column(table, c))]).WriteTo(x);
        SheetData(x, table);
        Element("autoFilter", Value("ref", range)).WriteTo(x);
        Element("ignoredErrors", Element("ignoredError", Value("sqref", range), Value("numberStoredAsText", 1))).WriteTo(x);
        x.WriteEndElement();
    }

    private static XElement FrozenHeaderView(bool selected) => Element("sheetViews", Element("sheetView",
        [.. selected ? [Value("tabSelected", 1)] : Array.Empty<XObject>(), Value("workbookViewId", 0),
         Element("pane", Value("ySplit", 1), Value("topLeftCell", "A2"), Value("activePane", "bottomLeft"), Value("state", "frozen")),
         Element("selection", Value("pane", "bottomLeft"))]));

    private static XElement Column(ReportTable table, int column) =>
        Element("col", Value("min", column + 1), Value("max", column + 1), Value("width", Width(table, column)), Value("customWidth", 1));

    private static void SheetData(XmlWriter x, ReportTable table)
    {
        x.WriteStartElement("sheetData", Main);
        Row(x, 1, [.. table.Columns.Select(c => c.Header)]);
        for (var r = 0; r < table.Rows.Count; r++) Row(x, r + 2, table.Rows[r]);
        x.WriteEndElement();
    }

    private static void Row(XmlWriter x, int row, IReadOnlyList<object?> cells)
    {
        var number = row.ToString(CultureInfo.InvariantCulture);
        x.WriteStartElement("row", Main);
        x.WriteAttributeString("r", number);
        foreach (var c in Enumerable.Range(0, cells.Count).Where(c => cells[c] is not null))
        {
            x.WriteStartElement("c", Main);
            x.WriteAttributeString("r", CellReference.Column(c) + number);
            Cell(x, cells[c]!, row == 1 ? StylesPart.HeaderStyle : StylesPart.TextStyle);
            x.WriteEndElement();
        }
        x.WriteEndElement();
    }

    private static void Cell(XmlWriter x, object value, int textStyle)
    {
        switch (value)
        {
            case DateTimeOffset t:
                x.WriteAttributeString("s", StylesPart.TimeStyle.ToString(CultureInfo.InvariantCulture));
                x.WriteElementString("v", Main, t.UtcDateTime.ToOADate().ToString("R", CultureInfo.InvariantCulture));
                break;
            case int or long or double or decimal:
                x.WriteElementString("v", Main, Convert.ToDouble(value, CultureInfo.InvariantCulture).ToString("R", CultureInfo.InvariantCulture));
                break;
            default:
                InlineString.Write(x, value.ToString() ?? "", textStyle);
                break;
        }
    }

    private static int Width(ReportTable table, int column)
    {
        static int Display(object? v) => v switch
        {
            null => 0,
            DateTimeOffset => 19,
            _ => (v.ToString() ?? "").Sum(ch => ch >= 0x1100 ? 2 : 1),
        };
        return Math.Clamp(table.Rows.Select(r => Display(r[column])).Append(Display(table.Columns[column].Header)).Max() + 2, 8, 60);
    }
}

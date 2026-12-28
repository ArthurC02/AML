using System.Globalization;
using System.Xml;
using static Aml.Infra.Cases.Report.Xlsx.OpenXmlNamespaces;

namespace Aml.Infra.Cases.Report.Xlsx;

internal static class WorksheetPart
{
    public static void Write(XmlWriter x, Sheet sheet, bool selected)
    {
        x.WriteStartElement("worksheet", Main);
        x.WriteStartElement("dimension", Main);
        x.WriteAttributeString("ref", CellReference.Range(sheet));
        x.WriteEndElement();
        FrozenHeaderView(x, selected);
        Columns(x, sheet);
        SheetData(x, sheet);
        x.WriteStartElement("autoFilter", Main);
        x.WriteAttributeString("ref", CellReference.Range(sheet));
        x.WriteEndElement();
        IgnoredNumbersAsText(x, sheet);
        x.WriteEndElement();
    }

    private static void FrozenHeaderView(XmlWriter x, bool selected)
    {
        x.WriteStartElement("sheetViews", Main);
        x.WriteStartElement("sheetView", Main);
        if (selected) x.WriteAttributeString("tabSelected", "1");
        x.WriteAttributeString("workbookViewId", "0");
        x.WriteStartElement("pane", Main);
        x.WriteAttributeString("ySplit", "1");
        x.WriteAttributeString("topLeftCell", "A2");
        x.WriteAttributeString("activePane", "bottomLeft");
        x.WriteAttributeString("state", "frozen");
        x.WriteEndElement();
        x.WriteStartElement("selection", Main);
        x.WriteAttributeString("pane", "bottomLeft");
        x.WriteEndElement();
        x.WriteEndElement();
        x.WriteEndElement();
    }

    private static void Columns(XmlWriter x, Sheet sheet)
    {
        x.WriteStartElement("cols", Main);
        for (var c = 0; c < sheet.Header.Count; c++)
        {
            x.WriteStartElement("col", Main);
            var n = (c + 1).ToString(CultureInfo.InvariantCulture);
            x.WriteAttributeString("min", n);
            x.WriteAttributeString("max", n);
            x.WriteAttributeString("width", Width(sheet, c).ToString(CultureInfo.InvariantCulture));
            x.WriteAttributeString("customWidth", "1");
            x.WriteEndElement();
        }
        x.WriteEndElement();
    }

    private static void SheetData(XmlWriter x, Sheet sheet)
    {
        x.WriteStartElement("sheetData", Main);
        Row(x, 1, [.. sheet.Header]);
        for (var r = 0; r < sheet.Rows.Count; r++) Row(x, r + 2, sheet.Rows[r]);
        x.WriteEndElement();
    }

    private static void IgnoredNumbersAsText(XmlWriter x, Sheet sheet)
    {
        x.WriteStartElement("ignoredErrors", Main);
        x.WriteStartElement("ignoredError", Main);
        x.WriteAttributeString("sqref", CellReference.Range(sheet));
        x.WriteAttributeString("numberStoredAsText", "1");
        x.WriteEndElement();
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
            Value(x, cells[c]!, row == 1 ? StylesPart.HeaderStyle : StylesPart.TextStyle);
            x.WriteEndElement();
        }
        x.WriteEndElement();
    }

    private static void Value(XmlWriter x, object value, int textStyle)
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

    private static double Width(Sheet sheet, int column)
    {
        static int Display(object? v) => v switch
        {
            null => 0,
            DateTimeOffset => 19,
            _ => (v.ToString() ?? "").Sum(ch => ch >= 0x1100 ? 2 : 1),
        };
        var widest = sheet.Rows.Select(r => column < r.Count ? Display(r[column]) : 0).Append(Display(sheet.Header[column])).Max();
        return Math.Clamp(widest + 2, 8, 60);
    }
}

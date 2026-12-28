using System.Globalization;
using System.Xml;
using static Aml.Infra.Cases.Report.Xlsx.OpenXmlNamespaces;

namespace Aml.Infra.Cases.Report.Xlsx;

internal static class WorkbookPart
{
    public static void Write(XmlWriter x, IReadOnlyList<Sheet> sheets)
    {
        x.WriteStartElement("workbook", Main);
        x.WriteAttributeString("xmlns", "r", null, Relationships);
        Sheets(x, sheets);
        FilterRanges(x, sheets);
        x.WriteEndElement();
    }

    private static void Sheets(XmlWriter x, IReadOnlyList<Sheet> sheets)
    {
        x.WriteStartElement("sheets", Main);
        for (var i = 0; i < sheets.Count; i++)
        {
            x.WriteStartElement("sheet", Main);
            x.WriteAttributeString("name", sheets[i].Name);
            x.WriteAttributeString("sheetId", (i + 1).ToString(CultureInfo.InvariantCulture));
            x.WriteAttributeString("id", Relationships, $"rId{i + 1}");
            x.WriteEndElement();
        }
        x.WriteEndElement();
    }

    private static void FilterRanges(XmlWriter x, IReadOnlyList<Sheet> sheets)
    {
        x.WriteStartElement("definedNames", Main);
        for (var i = 0; i < sheets.Count; i++)
        {
            x.WriteStartElement("definedName", Main);
            x.WriteAttributeString("name", "_xlnm._FilterDatabase");
            x.WriteAttributeString("localSheetId", i.ToString(CultureInfo.InvariantCulture));
            x.WriteAttributeString("hidden", "1");
            x.WriteString($"'{sheets[i].Name.Replace("'", "''", StringComparison.Ordinal)}'!{CellReference.Absolute(CellReference.Range(sheets[i]))}");
            x.WriteEndElement();
        }
        x.WriteEndElement();
    }
}

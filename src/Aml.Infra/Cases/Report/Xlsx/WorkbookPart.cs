using System.Xml.Linq;
using Aml.Core.Cases.Report;
using static Aml.Infra.Cases.Report.Xlsx.OpenXml;

namespace Aml.Infra.Cases.Report.Xlsx;

internal static class WorkbookPart
{
    public static XElement Of(IReadOnlyList<ReportTable> tables) =>
        Element("workbook", new XAttribute(XNamespace.Xmlns + "r", Relationships), Element("sheets", [.. tables.Select(Sheet)]), Element("definedNames", [.. tables.Select(FilterRange)]));

    private static XElement Sheet(ReportTable table, int index) =>
        Element("sheet", Value("name", table.Name), Value("sheetId", index + 1), new XAttribute(XName.Get("id", Relationships), $"rId{index + 1}"));

    private static XElement FilterRange(ReportTable table, int index) =>
        Element("definedName", Value("name", "_xlnm._FilterDatabase"), Value("localSheetId", index), Value("hidden", 1), new XText($"'{table.Name}'!{CellReference.Range(table, "$")}"));
}

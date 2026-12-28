using Aml.Core.Cases.Report;
using Aml.Services.Ports;

namespace Aml.Infra.Cases.Report.Xlsx;

public sealed class XlsxReportSink : ICaseReportSink
{
    public ReportFormat Format { get; } = new("xlsx", "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", "xlsx");

    public void Emit(CaseReport report, Stream output)
    {
        var tables = report.Tables;
        using var package = new XlsxPackage(output, report.Stamp);
        package.Part("[Content_Types].xml", XlsxPackage.ContentTypes(tables.Count).WriteTo);
        package.Part("_rels/.rels", XlsxPackage.Rels([("officeDocument", "xl/workbook.xml")]).WriteTo);
        package.Part("xl/workbook.xml", WorkbookPart.Of(tables).WriteTo);
        package.Part("xl/_rels/workbook.xml.rels", XlsxPackage.Rels([.. tables.Select((_, i) => ("worksheet", $"worksheets/sheet{i + 1}.xml")), ("styles", "styles.xml")]).WriteTo);
        package.Part("xl/styles.xml", StylesPart.Styles().WriteTo);
        foreach (var (i, table) in tables.Index()) package.Part($"xl/worksheets/sheet{i + 1}.xml", x => WorksheetPart.Write(x, table, selected: i == 0));
    }
}

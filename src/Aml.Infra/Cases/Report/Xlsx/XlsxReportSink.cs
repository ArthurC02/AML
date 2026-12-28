using System.Xml.Linq;
using Aml.Core.Cases.Report;
using Aml.Services.Ports;
using static Aml.Infra.Cases.Report.Xlsx.OpenXml;

namespace Aml.Infra.Cases.Report.Xlsx;

public sealed class XlsxReportSink : ICaseReportSink
{
    private readonly ReviewSheet flow = FlowSheet.Of();

    public ReportFormat Format { get; } = new("xlsx", "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", "xlsx");

    public void Emit(CaseReport report, Stream output)
    {
        var candidates = report.Candidates.Select((page, i) => new CandidateSheet(page, i + 1)).ToList();
        ReviewSheet[] sheets = [flow, .. candidates.Select(candidate => candidate.Sheet()), new OverviewSheet(report, candidates).Sheet()];
        using var package = new XlsxPackage(output, report.Stamp);
        package.Part("[Content_Types].xml", XlsxPackage.ContentTypes(sheets.Length).WriteTo);
        package.Part("_rels/.rels", XlsxPackage.Rels([("officeDocument", "xl/workbook.xml")]).WriteTo);
        package.Part("xl/workbook.xml", Workbook(sheets).WriteTo);
        package.Part("xl/_rels/workbook.xml.rels", XlsxPackage.Rels([.. sheets.Select((_, i) => ("worksheet", $"worksheets/sheet{i + 1}.xml")), ("styles", "styles.xml")]).WriteTo);
        package.Part("xl/styles.xml", ReviewStyles.Part().WriteTo);
        foreach (var (i, sheet) in sheets.Index()) package.Part($"xl/worksheets/sheet{i + 1}.xml", x => ReviewSheetPart.Write(x, sheet, selected: i == 0));
    }

    private static XElement Workbook(IReadOnlyList<ReviewSheet> sheets) => Element("workbook", new XAttribute(XNamespace.Xmlns + "r", Relationships),
        Element("sheets", [.. sheets.Select((sheet, i) => Element("sheet", Value("name", sheet.Name), Value("sheetId", i + 1), new XAttribute(XName.Get("id", Relationships), $"rId{i + 1}")))]),
        Element("calcPr", Value("calcId", 191029), Value("fullCalcOnLoad", 1)));
}

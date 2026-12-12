using Aml.Core.Cases.Report;
using Aml.Services.Ports;

namespace Aml.Infra.Cases.Report.Xlsx;

/// <summary>Writes a Case report as an .xlsx workbook, a table a sheet in the report's order, stamped with its revision's time.</summary>
public sealed class XlsxReportSink : ICaseReportSink
{
    public ReportFormat Format { get; } = new("xlsx", Xlsx.ContentType, "xlsx");

    public void Emit(CaseReport report, Stream output) =>
        Xlsx.Write(output, [.. report.Tables.Select(t => new Sheet(t.Name, [.. t.Columns.Select(col => col.Header)], t.Rows))], report.Stamp);
}

using Aml.Core.Cases.Report;
using Aml.Services.Ports;

namespace Aml.Infra.Cases.Report.Xlsx;

public sealed class XlsxReportSink : ICaseReportSink
{
    public ReportFormat Format { get; } = new("xlsx", Xlsx.ContentType, "xlsx");

    public void Emit(CaseReport report, Stream output) =>
        Xlsx.Write(output, [.. report.Tables.Select(t => new Sheet(t.Name, [.. t.Columns.Select(col => col.Header)], t.Rows))], report.Stamp);
}

using Aml.Core.Cases.Report;

namespace Aml.Services.Ports;

public interface ICaseReportSink
{
    ReportFormat Format { get; }

    void Emit(CaseReport report, Stream output);
}

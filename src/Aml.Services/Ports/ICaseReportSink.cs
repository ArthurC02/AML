using Aml.Core.Cases.Report;

namespace Aml.Services.Ports;

/// <summary>The sink of a Case report, a format each.</summary>
public interface ICaseReportSink
{
    ReportFormat Format { get; }

    void Emit(CaseReport report, Stream output);
}

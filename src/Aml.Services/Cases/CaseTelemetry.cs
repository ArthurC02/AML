using System.Diagnostics.Metrics;
using Aml.Services.Host;

namespace Aml.Services.Cases;

public static class CaseTelemetry
{
    public static readonly Counter<long> Analyses = AmlTelemetry.Meter.CreateCounter<long>("aml.analyses");

    public static readonly Histogram<double> AnalysisDuration = AmlTelemetry.Meter.CreateHistogram<double>("aml.analysis.duration", "ms");

    public static readonly Counter<long> Workbooks = AmlTelemetry.Meter.CreateCounter<long>("aml.workbooks");

    public static readonly Histogram<double> WorkbookDuration = AmlTelemetry.Meter.CreateHistogram<double>("aml.workbook.duration", "ms");

    public static readonly Histogram<long> WorkbookSize = AmlTelemetry.Meter.CreateHistogram<long>("aml.workbook.size", "By");
}

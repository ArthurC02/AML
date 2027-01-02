using System.Diagnostics.Metrics;
using Aml.Services.Host;

namespace Aml.Services.Cases;

public static class CaseTelemetry
{
    public static readonly Counter<long> Analyses = AmlTelemetry.Meter.CreateCounter<long>("aml.analyses");

    public static readonly Histogram<double> AnalysisDuration = AmlTelemetry.Meter.CreateHistogram<double>("aml.analysis.duration", "ms");

    public static readonly Counter<long> Reports = AmlTelemetry.Meter.CreateCounter<long>("aml.reports");
}

using System.Diagnostics;
using System.Diagnostics.Metrics;

namespace Aml.Services;

/// <summary>The one activity source and meter every owner's instruments are made from (CaseTelemetry, JobTelemetry,
/// ReadingTelemetry, PlatformTelemetry); dashboards and alerts select by this name.</summary>
public static class AmlTelemetry
{
    public const string Name = "Aml";

    public static readonly ActivitySource Source = new(Name);

    internal static readonly Meter Meter = new(Name);
}

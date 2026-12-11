using System.Diagnostics;
using System.Diagnostics.Metrics;

namespace Aml.Services.Host;

/// <summary>The one activity source and meter every owner's telemetry class makes its instruments from; dashboards and alerts select by it.</summary>
public static class AmlTelemetry
{
    public const string Name = "Aml";

    public static readonly ActivitySource Source = new(Name);

    internal static readonly Meter Meter = new(Name);
}

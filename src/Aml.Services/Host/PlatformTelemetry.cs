using System.Diagnostics.Metrics;

namespace Aml.Services.Host;

public static class PlatformTelemetry
{
    public static readonly Counter<long> PlatformUnavailable = AmlTelemetry.Meter.CreateCounter<long>("aml.platform.unavailable");
}

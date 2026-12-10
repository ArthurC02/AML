using System.Diagnostics.Metrics;

namespace Aml.Services;

public static class PlatformTelemetry
{
    /// <summary>Requests answered 503; a batch job the platform fails is in <see cref="JobTelemetry.JobAttempts"/>.</summary>
    public static readonly Counter<long> PlatformUnavailable = AmlTelemetry.Meter.CreateCounter<long>("aml.platform.unavailable");
}

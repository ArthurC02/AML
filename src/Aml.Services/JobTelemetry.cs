using System.Diagnostics.Metrics;

namespace Aml.Services;

public static class JobTelemetry
{
    /// <summary>DEAD_LETTER counted once for every job reaching it, whichever path.</summary>
    public static readonly Counter<long> JobAttempts = AmlTelemetry.Meter.CreateCounter<long>("aml.job.attempts");
}

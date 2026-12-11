using System.Diagnostics.Metrics;
using Aml.Services.Host;

namespace Aml.Services.Jobs;

public static class JobTelemetry
{
    /// <summary>DEAD_LETTER counted once for every job reaching it, whichever path.</summary>
    public static readonly Counter<long> JobAttempts = AmlTelemetry.Meter.CreateCounter<long>("aml.job.attempts");
}

using System.Diagnostics.Metrics;
using Aml.Services.Host;

namespace Aml.Services.Jobs;

public static class JobTelemetry
{
    private static readonly Counter<long> Attempts = AmlTelemetry.Meter.CreateCounter<long>("aml.job.attempts");

    public static readonly Counter<long> FailedRounds = AmlTelemetry.Meter.CreateCounter<long>("aml.job.rounds.failed");

    public static readonly Histogram<long> JobWait = AmlTelemetry.Meter.CreateHistogram<long>("aml.job.wait", "s");

    public static void Ended(string outcome, int count = 1) => Attempts.Add(count, new KeyValuePair<string, object?>("outcome", outcome));

    public static void Deferred(string errorCode) => Attempts.Add(1, new("outcome", "DEFERRED"), new("error_code", errorCode));

    public static void Failed(string errorCode, bool deadLetter, int count = 1) =>
        Attempts.Add(count, new("outcome", deadLetter ? "DEAD_LETTER" : "RETRY"), new("error_code", errorCode));
}

using System.Diagnostics;
using System.Diagnostics.Metrics;

namespace Aml.Services;

public static class AmlTelemetry
{
    public const string Name = "Aml";

    public static readonly ActivitySource Source = new(Name);

    private static readonly Meter Meter = new(Name);

    /// <summary>Analysis revisions, tagged with case result (NotEvaluated: incomplete).</summary>
    public static readonly Counter<long> Analyses = Meter.CreateCounter<long>("aml.analyses");

    /// <summary>Batch job attempts, tagged with outcome (SUCCEEDED, RETRY, DEFERRED, RECLAIMED, RELEASED on shutdown, and
    /// DEAD_LETTER once for every job reaching it: a failed attempt, a lease reclaimed past the attempts (LEASE_EXPIRED), a
    /// release past the limit (RELEASE_LIMIT)) and error code.</summary>
    public static readonly Counter<long> JobAttempts = Meter.CreateCounter<long>("aml.job.attempts");

    /// <summary>Requests the bank host answered 503 PLATFORM_UNAVAILABLE; a batch job the platform fails is in <see cref="JobAttempts"/>.</summary>
    public static readonly Counter<long> PlatformUnavailable = Meter.CreateCounter<long>("aml.platform.unavailable");

    /// <summary>Stage reader calls, tagged with reader (its name) and outcome: ANSWERED, or the kind of failure of a missing
    /// answer as LoggingStageReader logs it (the exception's type name, or <c>no answer</c>).</summary>
    public static readonly Counter<long> StageReaderCalls = Meter.CreateCounter<long>("aml.stage.reader.calls");

    /// <summary>Page judgments, one per page read with a judge, tagged with outcome (JUDGED, UNANSWERED).</summary>
    public static readonly Counter<long> PageJudgmentCalls = Meter.CreateCounter<long>("aml.page.judgment.calls");

    public static readonly Histogram<double> AnalysisDuration = Meter.CreateHistogram<double>("aml.analysis.duration", "ms");

    /// <summary>Case workbooks issued, tagged with view (summary, full).</summary>
    public static readonly Counter<long> Workbooks = Meter.CreateCounter<long>("aml.workbooks");

    /// <summary>Time to build one Case workbook, reads included, tagged with view.</summary>
    public static readonly Histogram<double> WorkbookDuration = Meter.CreateHistogram<double>("aml.workbook.duration", "ms");

    /// <summary>Size of one Case workbook, tagged with view.</summary>
    public static readonly Histogram<long> WorkbookSize = Meter.CreateHistogram<long>("aml.workbook.size", "By");
}

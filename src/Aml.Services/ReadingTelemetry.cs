using System.Diagnostics.Metrics;

namespace Aml.Services;

public static class ReadingTelemetry
{
    public static readonly Counter<long> StageReaderCalls = AmlTelemetry.Meter.CreateCounter<long>("aml.stage.reader.calls");

    public static readonly Counter<long> PageJudgmentCalls = AmlTelemetry.Meter.CreateCounter<long>("aml.page.judgment.calls");
}

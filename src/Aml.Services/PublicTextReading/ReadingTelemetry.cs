using System.Diagnostics.Metrics;
using Aml.Services.Host;

namespace Aml.Services.PublicTextReading;

public static class ReadingTelemetry
{
    public static readonly Counter<long> StageReaderCalls = AmlTelemetry.Meter.CreateCounter<long>("aml.stage.reader.calls");

    public static readonly Counter<long> PageJudgmentCalls = AmlTelemetry.Meter.CreateCounter<long>("aml.page.judgment.calls");

    public static readonly Counter<long> ArticleFactsDropped = AmlTelemetry.Meter.CreateCounter<long>("aml.article.facts.dropped");
}

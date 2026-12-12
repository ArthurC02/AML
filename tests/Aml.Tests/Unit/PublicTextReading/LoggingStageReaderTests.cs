using Aml.Core.PublicTextReading.Stages;
using Aml.Hosting.PublicTextReading;
using Microsoft.Extensions.Logging;

namespace Aml.Tests.Unit.PublicTextReading;

/// <summary>A stage reader's missing answer is logged for operations, without the text or names it was given.</summary>
[Unit(typeof(LoggingStageReader))]
public class LoggingStageReaderTests
{
    private const string News = "臺北地檢署今日依詐欺罪嫌起訴張文華。";

    private sealed class Capturing : ILogger
    {
        public List<(LogLevel Level, string Message)> Entries { get; } = [];
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => true;
        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) =>
            Entries.Add((logLevel, formatter(state, exception) + (exception is null ? "" : " " + exception)));
    }

    // Takes 1.5 s, then gives no answer or throws an exception whose message quotes the request (as a failing client's may).
    private sealed class Failing(ManualTimeProvider clock, bool throws) : IStageReader
    {
        public string Name => "llm";

        public StageAnswer? Read(string text, IReadOnlyList<string> names)
        {
            clock.Advance(TimeSpan.FromMilliseconds(1500));
            return throws ? throw new InvalidOperationException("request was: " + text + " " + string.Join(",", names)) : null;
        }
    }

    [Theory]
    [InlineData(false, "no answer")]
    [InlineData(true, "InvalidOperationException")]
    public void A_missing_answer_is_one_warning_with_the_reader_the_failure_and_the_time(bool throws, string failure)
    {
        var clock = new ManualTimeProvider(DateTimeOffset.UnixEpoch);
        var log = new Capturing();
        var reader = new LoggingStageReader(new Failing(clock, throws), log, clock);

        if (throws) Assert.Contains("張文華", Assert.Throws<InvalidOperationException>(() => reader.Read(News, ["張文華"])).Message, StringComparison.Ordinal);
        else Assert.Null(reader.Read(News, ["張文華"]));

        var (level, message) = Assert.Single(log.Entries);
        Assert.Equal((LogLevel.Warning, $"Stage reader llm gave no answer ({failure}) after 1500 ms"), (level, message));
        Assert.DoesNotContain("張文華", message, StringComparison.Ordinal);
        Assert.Equal("llm", reader.Name);
    }

    private sealed class Answering(string name) : IStageReader
    {
        public string Name => name;
        public StageAnswer? Read(string text, IReadOnlyList<string> names) => new(LegalStage.Indicted);
    }

    /// <summary>Every call is counted in aml.stage.reader.calls by reader and outcome only: ANSWERED, or the failure the
    /// warning names; a call whose caller was cancelled is not counted. Measurements of this test's flow only (FlowMeasurements).</summary>
    [Fact]
    public async Task Each_call_is_counted_by_reader_and_outcome_and_nothing_else()
    {
        var clock = new ManualTimeProvider(DateTimeOffset.UnixEpoch);
        var log = new Capturing();
        var ct = TestContext.Current.CancellationToken;
        using var calls = new FlowMeasurements("aml.stage.reader.calls");

        Assert.NotNull(new LoggingStageReader(new Answering("classifier"), log, clock).Read(News, ["張文華"]));
        Assert.Throws<InvalidOperationException>(() => new LoggingStageReader(new Failing(clock, throws: true), log, clock).Read(News, ["張文華"]));
        var observe = LoggingStageReader.ObserveCalls(log, clock);
        await observe("llm", () => Task.FromResult<StageAnswer?>(new(LegalStage.Indicted)), ct);
        await observe("llm", () => Task.FromResult<StageAnswer?>(null), ct);
        await observe("llm", () => Task.FromResult<StageAnswer?>(null), new CancellationToken(canceled: true));

        Assert.Equal([
            (1L, "classifier", "ANSWERED"), (1L, "llm", "InvalidOperationException"), (1L, "llm", "ANSWERED"), (1L, "llm", "no answer")],
            calls.Seen.Select(m => (m.Value, (string)m.Tags["reader"]!, (string)m.Tags["outcome"]!)));
        Assert.All(calls.Seen, m => Assert.Equal(["outcome", "reader"], m.Tags.Keys.Order(StringComparer.Ordinal)));
    }

}

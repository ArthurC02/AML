using Aml.Core.PublicTextReading.Stages;
using Aml.Hosting.PublicTextReading;
using Aml.Services.PublicTextReading;
using Microsoft.Extensions.Logging;

namespace Aml.Tests.Unit.Screening;

/// <summary>A stage reader's missing answer is logged for operations, without the text or names it was given.</summary>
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

    /// <summary>An awaited call (a Case's language-model answers read ahead) gives the same warning, nothing when it answers,
    /// and nothing when the caller's token is cancelled: that analysis is discarded, not missing an answer.</summary>
    [Fact]
    public async Task An_awaited_call_without_an_answer_is_the_same_warning_and_a_cancelled_caller_none()
    {
        var clock = new ManualTimeProvider(DateTimeOffset.UnixEpoch);
        var log = new Capturing();
        var observe = LoggingStageReader.ObserveCalls(log, clock);
        var ct = TestContext.Current.CancellationToken;
        var cancelled = new CancellationToken(canceled: true);
        Task<StageAnswer?> Late() { clock.Advance(TimeSpan.FromMilliseconds(1500)); return Task.FromException<StageAnswer?>(new TimeoutException()); }

        Assert.Equal(new StageAnswer(LegalStage.Indicted), await observe("llm", () => Task.FromResult<StageAnswer?>(new(LegalStage.Indicted)), ct));
        Assert.Null(await observe("llm", () => { clock.Advance(TimeSpan.FromMilliseconds(1500)); return Task.FromResult<StageAnswer?>(null); }, ct));
        await Assert.ThrowsAsync<TimeoutException>(() => observe("llm", Late, ct));
        await Assert.ThrowsAsync<HttpRequestException>(() => observe("llm", () => Task.FromException<StageAnswer?>(new HttpRequestException()), ct));
        await Assert.ThrowsAsync<TaskCanceledException>(() => observe("llm", () => Task.FromException<StageAnswer?>(new TaskCanceledException()), cancelled));
        await Assert.ThrowsAsync<HttpRequestException>(() => observe("llm", () => Task.FromException<StageAnswer?>(new HttpRequestException()), cancelled));

        Assert.Equal([(LogLevel.Warning, "Stage reader llm gave no answer (no answer) after 1500 ms"), (LogLevel.Warning, "Stage reader llm gave no answer (TimeoutException) after 1500 ms"),
            (LogLevel.Warning, "Stage reader llm gave no answer (HttpRequestException) after 0 ms")], log.Entries);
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

    /// <summary>A spent budget is told apart from the model's own failures (TimeoutException, HttpRequestException,
    /// InvalidDataException from OllamaStageReader): the model is not asked and the warning names the budget.</summary>
    [Fact]
    public void A_spent_budget_is_logged_as_such_and_the_model_is_not_asked()
    {
        var clock = new ManualTimeProvider(DateTimeOffset.UnixEpoch);
        var log = new Capturing();
        var asked = 0;
        var budgeted = new BudgetedStageReader("llm", (_, _, _) => { asked++; return null; }, TimeSpan.FromSeconds(60), TimeSpan.FromSeconds(1));
        var reader = new LoggingStageReader(budgeted.ForAnalysis(clock), log, clock);

        Assert.Throws<StageBudgetSpentException>(() => reader.Read(News, ["張文華"]));

        Assert.Equal(0, asked);
        Assert.Equal((LogLevel.Warning, "Stage reader llm gave no answer (StageBudgetSpentException) after 0 ms"), Assert.Single(log.Entries));
    }
}

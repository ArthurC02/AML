using Aml.Core.PublicTextReading.Stages;
using Aml.Hosting.PublicTextReading;
using Aml.Services.PublicTextReading.Stages;
using Microsoft.Extensions.Logging;

namespace Aml.Tests.Architecture.PublicTextReading;

[Architecture(typeof(LoggingStageReader))]
public class LoggingStageReaderBudgetTests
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

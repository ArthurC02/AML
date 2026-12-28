using Aml.Hosting.PublicTextReading;
using Microsoft.Extensions.Logging;

namespace Aml.Tests.Unit.PublicTextReading;

[Unit(typeof(ReadingLog))]
public class ReadingLogTests
{
    private sealed class Capturing : ILogger
    {
        public List<(LogLevel Level, string Message)> Entries { get; } = [];
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => true;
        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) =>
            Entries.Add((logLevel, formatter(state, exception)));
    }

    [Fact]
    public void A_missing_answer_is_one_warning_with_the_reader_the_failure_and_the_time()
    {
        var log = new Capturing();

        ReadingLog.ObserveNoAnswers(log)("llm", "TimeoutException", TimeSpan.FromMilliseconds(1500));

        Assert.Equal((LogLevel.Warning, "Stage reader llm gave no answer (TimeoutException) after 1500 ms"), Assert.Single(log.Entries));
    }
}

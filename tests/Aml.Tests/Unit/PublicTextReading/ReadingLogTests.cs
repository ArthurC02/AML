using Aml.Core.PublicTextReading.Documents;
using Aml.Hosting.PublicTextReading;
using Microsoft.Extensions.Logging;

namespace Aml.Tests.Unit.PublicTextReading;

[Unit(typeof(ReadingLog))]
public class ReadingLogTests
{
    private static readonly DocumentId DocumentId = DocumentId.Parse("0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef");
    private const string Party = "獨特當事人名稱甲乙丙";

    private sealed class Capturing : ILogger
    {
        public List<(LogLevel Level, string Message, IReadOnlyList<KeyValuePair<string, object?>> State)> Entries { get; } = [];
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => true;
        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) =>
            Entries.Add((logLevel, formatter(state, exception), state as IReadOnlyList<KeyValuePair<string, object?>> ?? []));
    }

    [Fact]
    public void A_missing_answer_is_one_warning_with_the_reader_the_failure_and_the_time()
    {
        var log = new Capturing();

        ReadingLog.ObserveNoAnswers(log)("llm", "TimeoutException", TimeSpan.FromMilliseconds(1500));

        var (level, message, _) = Assert.Single(log.Entries);
        Assert.Equal((LogLevel.Warning, "Stage reader llm gave no answer (TimeoutException) after 1500 ms"), (level, message));
    }

    [Theory]
    [InlineData(true, "ASSESSED", "CRIME", "KEY", 1)]
    [InlineData(false, "UNANSWERED", "-", "-", 0)]
    public void An_assessment_is_logged_with_the_document_the_counts_the_codes_and_the_time_and_nothing_else(bool assessed, string outcome, string category, string tier, int parties)
    {
        var log = new Capturing();
        var assessment = assessed
            ? new PageAssessment(PageAssessmentStatus.Assessed, PageCategory.Crime, false, PageTier.Key, [new PageParty(Party, PagePartyKind.Person)], "gemma4:b64492afbfab")
            : new PageAssessment(PageAssessmentStatus.Unanswered, null, false, null, [], "gemma4:b64492afbfab");

        ReadingLog.ObservePageAssessments(log)(new(DocumentId, 2, assessment, TimeSpan.FromMilliseconds(1234)));

        var (level, message, state) = Assert.Single(log.Entries);
        Assert.Equal(LogLevel.Information, level);
        Assert.Equal($"Page {DocumentId} assessed: 2 pieces asked, {outcome}, category {category}, tier {tier}, {parties} parties, 1234 ms", message);
        Assert.Equal(
            [("DocumentId", (object?)DocumentId.ToString()), ("Pieces", 2), ("Outcome", outcome), ("Category", category), ("Tier", tier), ("Parties", parties), ("ElapsedMs", 1234d),
                ("{OriginalFormat}", "Page {DocumentId} assessed: {Pieces} pieces asked, {Outcome}, category {Category}, tier {Tier}, {Parties} parties, {ElapsedMs:0} ms")],
            state.Select(kv => (kv.Key, kv.Value)));
        Assert.DoesNotContain(Party, message, StringComparison.Ordinal);
    }

    [Fact]
    public void An_assessor_failure_is_logged_with_its_kind_only()
    {
        var log = new Capturing();

        ReadingLog.ObservePageAssessorFailures(log)("TimeoutException");

        var (level, message, state) = Assert.Single(log.Entries);
        Assert.Equal((LogLevel.Warning, "Page assessor gave no answer (TimeoutException)"), (level, message));
        Assert.Equal([("Failure", (object?)"TimeoutException"), ("{OriginalFormat}", "Page assessor gave no answer ({Failure})")], state.Select(kv => (kv.Key, kv.Value)));
    }
}

using Aml.Core.Screening.Stage;
using Aml.Core.Shared;
using Aml.Services;
using Microsoft.Extensions.Logging;

namespace Aml.Hosting;

/// <summary>
/// Logs a stage reader's missing answer (watchlist-and-adverse-information.md#three-readers): one warning with the reader's
/// name, the kind of failure and the elapsed milliseconds. The kind is the exception's type name: TimeoutException,
/// HttpRequestException (HTTP status or transport), InvalidDataException (an unreadable reply), StageBudgetSpentException,
/// or the classifier's own; <c>no answer</c> when a reader returned null without a reason. Never the news text, the
/// names or an exception message, which may quote the reply or the request. The answer or the exception passes unchanged.
/// Every call it sees, answered or not, is counted in aml.stage.reader.calls by reader and outcome (ANSWERED, or that kind).
/// </summary>
public sealed partial class LoggingStageReader(IStageReader inner, ILogger logger, TimeProvider clock) : IStageReader
{
    public string Name => inner.Name;

    public StageAnswer? Read(string text, IReadOnlyList<string> names)
    {
        var started = clock.GetTimestamp();
        try
        {
            var answer = inner.Read(text, names);
            if (answer is null) NoAnswer(logger, inner.Name, "no answer", clock.GetElapsedTime(started).TotalMilliseconds);
            else Answered(inner.Name);
            return answer;
        }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            NoAnswer(logger, inner.Name, e.GetType().Name, clock.GetElapsedTime(started).TotalMilliseconds);
            throw;
        }
    }

    /// <summary>The same warning for one awaited call of the reader named in the first argument (InProcessNewsStageReadings
    /// for a Case's stage readings and PageService for a page read the language model's answers ahead,
    /// BudgetedStageReader.ReadAheadSessionAsync). A call that fails once the
    /// caller's token is cancelled is neither logged nor counted: that analysis is discarded, it has no missing answer.</summary>
    public static StageCallObserver ObserveCalls(ILogger logger, TimeProvider clock) => async (reader, call, ct) =>
    {
        var started = clock.GetTimestamp();
        try
        {
            var answer = await call().ConfigureAwait(false);
            if (answer is not null) Answered(reader);
            else if (!ct.IsCancellationRequested) NoAnswer(logger, reader, "no answer", clock.GetElapsedTime(started).TotalMilliseconds);
            return answer;
        }
        catch (Exception e) when (e is not OutOfMemoryException && !ct.IsCancellationRequested)
        {
            NoAnswer(logger, reader, e.GetType().Name, clock.GetElapsedTime(started).TotalMilliseconds);
            throw;
        }
    };

    private static void Answered(string reader) =>
        AmlTelemetry.StageReaderCalls.Add(1, new("reader", reader), new("outcome", "ANSWERED"));

    private static void NoAnswer(ILogger logger, string reader, string failure, double elapsedMs)
    {
        AmlTelemetry.StageReaderCalls.Add(1, new("reader", reader), new("outcome", failure));
        LogNoAnswer(logger, reader, failure, elapsedMs);
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Stage reader {Reader} gave no answer ({Failure}) after {ElapsedMs:0} ms")]
    private static partial void LogNoAnswer(ILogger logger, string reader, string failure, double elapsedMs);

    /// <summary>Logs each page's judgment (PageService): the page id, the pieces asked, the outcome, the category and tier when
    /// judged, the count of parties and the time; never the text or a party's name.</summary>
    public static PageJudgmentObserver ObservePageJudgments(ILogger logger) => (pageId, asked, judgment, elapsed) =>
    {
        var (outcome, category, tier) = (EnumCodes.Code(judgment.Status), judgment.Category is { } c ? EnumCodes.Code(c) : "-", judgment.Tier is { } t ? EnumCodes.Code(t) : "-");
        LogPageJudgment(logger, pageId, asked, outcome, category, tier, judgment.Parties.Count, elapsed.TotalMilliseconds);
    };

    [LoggerMessage(EventName = "PageJudgment", Level = LogLevel.Information,
        Message = "Page {PageId} judged: {Pieces} pieces asked, {Outcome}, category {Category}, tier {Tier}, {Parties} parties, {ElapsedMs:0} ms")]
    private static partial void LogPageJudgment(ILogger logger, string pageId, int pieces, string outcome, string category, string tier, int parties, double elapsedMs);

    /// <summary>Logs why one call of the page judge gave no answer (OllamaPageJudge's <c>failed</c>): the kind only.</summary>
    public static Action<string> ObservePageJudgeFailures(ILogger logger) => failure => PageJudgeNoAnswer(logger, failure);

    [LoggerMessage(EventName = "PageJudgeNoAnswer", Level = LogLevel.Warning, Message = "Page judge gave no answer ({Failure})")]
    private static partial void PageJudgeNoAnswer(ILogger logger, string failure);

    /// <summary>The same warning for a failed second look (StageSecondLookModel), under its own event name.</summary>
    [LoggerMessage(EventId = 0, EventName = "SecondLookNoAnswer", Level = LogLevel.Warning, Message = "Stage reader {Reader} gave no answer ({Failure}) after {ElapsedMs:0} ms")]
    internal static partial void SecondLookNoAnswer(ILogger logger, string reader, string failure, double elapsedMs);
}

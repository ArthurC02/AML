using Aml.Core.PublicTextReading.Stages;
using Aml.Core.SharedKernel;
using Aml.Services.PublicTextReading;
using Microsoft.Extensions.Logging;

namespace Aml.Hosting.PublicTextReading;

/// <summary>Logs the kind of failure only (the exception's type name), never the text, the names or an exception message,
/// which may quote the reply or the request.</summary>
public sealed partial class LoggingStageReader(IStageReader inner, ILogger logger, TimeProvider clock) : IStageReader
{
    public string Name => inner.Name;

    public StageAnswer? Read(string text, IReadOnlyList<string> names)
    {
        var started = clock.GetTimestamp();
        try
        {
            var answer = inner.Read(text, names);
            Settled(logger, clock, started, inner.Name, answer, discarded: false);
            return answer;
        }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            NoAnswer(logger, inner.Name, e.GetType().Name, clock.GetElapsedTime(started).TotalMilliseconds);
            throw;
        }
    }

    /// <summary>A call that fails once the caller's token is cancelled is neither logged nor counted: that analysis is discarded.</summary>
    public static StageCallObserver ObserveCalls(ILogger logger, TimeProvider clock) => async (reader, call, ct) =>
    {
        var started = clock.GetTimestamp();
        try
        {
            var answer = await call().ConfigureAwait(false);
            Settled(logger, clock, started, reader, answer, discarded: ct.IsCancellationRequested);
            return answer;
        }
        catch (Exception e) when (e is not OutOfMemoryException && !ct.IsCancellationRequested)
        {
            NoAnswer(logger, reader, e.GetType().Name, clock.GetElapsedTime(started).TotalMilliseconds);
            throw;
        }
    };

    // A discarded analysis's missing answer is neither logged nor counted.
    private static void Settled(ILogger logger, TimeProvider clock, long started, string reader, StageAnswer? answer, bool discarded)
    {
        if (answer is not null) Answered(reader);
        else if (!discarded) NoAnswer(logger, reader, "no answer", clock.GetElapsedTime(started).TotalMilliseconds);
    }

    private static void Answered(string reader) =>
        ReadingTelemetry.StageReaderCalls.Add(1, new("reader", reader), new("outcome", "ANSWERED"));

    private static void NoAnswer(ILogger logger, string reader, string failure, double elapsedMs)
    {
        ReadingTelemetry.StageReaderCalls.Add(1, new("reader", reader), new("outcome", failure));
        LogNoAnswer(logger, reader, failure, elapsedMs);
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Stage reader {Reader} gave no answer ({Failure}) after {ElapsedMs:0} ms")]
    private static partial void LogNoAnswer(ILogger logger, string reader, string failure, double elapsedMs);

    public static PageJudgmentObserver ObservePageJudgments(ILogger logger) => (pageId, asked, judgment, elapsed) =>
    {
        var (outcome, category, tier) = (EnumCodes.Code(judgment.Status), judgment.Category is { } c ? EnumCodes.Code(c) : "-", judgment.Tier is { } t ? EnumCodes.Code(t) : "-");
        LogPageJudgment(logger, pageId, asked, outcome, category, tier, judgment.Parties.Count, elapsed.TotalMilliseconds);
    };

    [LoggerMessage(EventName = "PageJudgment", Level = LogLevel.Information,
        Message = "Page {PageId} judged: {Pieces} pieces asked, {Outcome}, category {Category}, tier {Tier}, {Parties} parties, {ElapsedMs:0} ms")]
    private static partial void LogPageJudgment(ILogger logger, Aml.Core.PublicTextReading.Pages.PageId pageId, int pieces, string outcome, string category, string tier, int parties, double elapsedMs);

    public static Action<string> ObservePageJudgeFailures(ILogger logger) => failure => PageJudgeNoAnswer(logger, failure);

    [LoggerMessage(EventName = "PageJudgeNoAnswer", Level = LogLevel.Warning, Message = "Page judge gave no answer ({Failure})")]
    private static partial void PageJudgeNoAnswer(ILogger logger, string failure);

    [LoggerMessage(EventId = 0, EventName = "SecondLookNoAnswer", Level = LogLevel.Warning, Message = "Stage reader {Reader} gave no answer ({Failure}) after {ElapsedMs:0} ms")]
    internal static partial void SecondLookNoAnswer(ILogger logger, string reader, string failure, double elapsedMs);
}

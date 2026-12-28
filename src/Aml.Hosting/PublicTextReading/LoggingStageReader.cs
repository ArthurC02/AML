using Aml.Core.PublicTextReading.Stages;
using Aml.Core.SharedKernel;
using Aml.Services.PublicTextReading;
using Microsoft.Extensions.Logging;

namespace Aml.Hosting.PublicTextReading;

public sealed partial class LoggingStageReader(IStageReader inner, ILogger logger, TimeProvider clock) : IStageReader
{
    public string Name => inner.Name;

    public StageAnswer? Read(string text, IReadOnlyList<string> names)
    {
        var asked = new Asked(inner.Name, logger, clock);
        try
        {
            var answer = inner.Read(text, names);
            asked.Settled(answer, discarded: false);
            return answer;
        }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            asked.NoAnswer(e.GetType().Name);
            throw;
        }
    }

    public static StageCallObserver ObserveCalls(ILogger logger, TimeProvider clock) => async (reader, call, ct) =>
    {
        var asked = new Asked(reader, logger, clock);
        try
        {
            var answer = await call().ConfigureAwait(false);
            asked.Settled(answer, discarded: ct.IsCancellationRequested);
            return answer;
        }
        catch (Exception e) when (e is not OutOfMemoryException && !ct.IsCancellationRequested)
        {
            asked.NoAnswer(e.GetType().Name);
            throw;
        }
    };

    private sealed partial class Asked(string name, ILogger logger, TimeProvider clock)
    {
        private readonly long _started = clock.GetTimestamp();

        public void Settled(StageAnswer? answer, bool discarded)
        {
            if (answer is not null) Count("ANSWERED");
            else if (!discarded) NoAnswer("no answer");
        }

        public void NoAnswer(string failure)
        {
            var elapsedMs = clock.GetElapsedTime(_started).TotalMilliseconds;
            Count(failure);
            LogNoAnswer(name, failure, elapsedMs);
        }

        private void Count(string outcome) => ReadingTelemetry.StageReaderCalls.Add(1, new("reader", name), new("outcome", outcome));

        [LoggerMessage(Level = LogLevel.Warning, Message = "Stage reader {Reader} gave no answer ({Failure}) after {ElapsedMs:0} ms")]
        private partial void LogNoAnswer(string reader, string failure, double elapsedMs);
    }

    public static PageJudgmentObserver ObservePageJudgments(ILogger logger) => page =>
    {
        var judgment = page.Judgment;
        var (id, outcome, category, tier) = (page.DocumentId.ToString(), EnumCodes.Code(judgment.Status), judgment.Category is { } c ? EnumCodes.Code(c) : "-", judgment.Tier is { } t ? EnumCodes.Code(t) : "-");
        LogPageJudgment(logger, id, page.PiecesAsked, outcome, category, tier, judgment.Parties.Count, page.Elapsed.TotalMilliseconds);
    };

    [LoggerMessage(EventName = "PageJudgment", Level = LogLevel.Information,
        Message = "Page {DocumentId} judged: {Pieces} pieces asked, {Outcome}, category {Category}, tier {Tier}, {Parties} parties, {ElapsedMs:0} ms")]
    private static partial void LogPageJudgment(ILogger logger, string documentId, int pieces, string outcome, string category, string tier, int parties, double elapsedMs);

    public static Action<string> ObservePageJudgeFailures(ILogger logger) => failure => PageJudgeNoAnswer(logger, failure);

    [LoggerMessage(EventName = "PageJudgeNoAnswer", Level = LogLevel.Warning, Message = "Page judge gave no answer ({Failure})")]
    private static partial void PageJudgeNoAnswer(ILogger logger, string failure);

    [LoggerMessage(EventId = 0, EventName = "SecondLookNoAnswer", Level = LogLevel.Warning, Message = "Stage reader {Reader} gave no answer ({Failure}) after {ElapsedMs:0} ms")]
    internal static partial void SecondLookNoAnswer(ILogger logger, string reader, string failure, double elapsedMs);
}

using Aml.Core.SharedKernel;
using Aml.Services.PublicTextReading;
using Microsoft.Extensions.Logging;

namespace Aml.Hosting.PublicTextReading;

public sealed partial class ReadingLog
{
    public static StageNoAnswerObserver ObserveNoAnswers(ILogger logger) => (reader, failure, elapsed) => StageReaderNoAnswer(logger, reader, failure, elapsed.TotalMilliseconds);

    [LoggerMessage(EventName = "StageReaderNoAnswer", Level = LogLevel.Warning, Message = "Stage reader {Reader} gave no answer ({Failure}) after {ElapsedMs:0} ms")]
    private static partial void StageReaderNoAnswer(ILogger logger, string reader, string failure, double elapsedMs);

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
}

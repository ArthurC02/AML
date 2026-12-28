using Aml.Core.SharedKernel;
using Aml.Services.PublicTextReading;
using Microsoft.Extensions.Logging;

namespace Aml.Hosting.PublicTextReading;

public sealed partial class ReadingLog
{
    public static StageNoAnswerObserver ObserveNoAnswers(ILogger logger) => (reader, failure, elapsed) => StageReaderNoAnswer(logger, reader, failure, elapsed.TotalMilliseconds);

    [LoggerMessage(EventName = "StageReaderNoAnswer", Level = LogLevel.Warning, Message = "Stage reader {Reader} gave no answer ({Failure}) after {ElapsedMs:0} ms")]
    private static partial void StageReaderNoAnswer(ILogger logger, string reader, string failure, double elapsedMs);

    public static PageAssessmentObserver ObservePageAssessments(ILogger logger) => page =>
    {
        var assessment = page.Assessment;
        var (id, outcome, category, tier) = (page.DocumentId.ToString(), EnumCodes.Code(assessment.Status), assessment.Category is { } c ? EnumCodes.Code(c) : "-", assessment.Tier is { } t ? EnumCodes.Code(t) : "-");
        LogPageAssessment(logger, id, page.PiecesAsked, outcome, category, tier, assessment.Parties.Count, page.Elapsed.TotalMilliseconds);
    };

    [LoggerMessage(EventName = "PageAssessment", Level = LogLevel.Information,
        Message = "Page {DocumentId} assessed: {Pieces} pieces asked, {Outcome}, category {Category}, tier {Tier}, {Parties} parties, {ElapsedMs:0} ms")]
    private static partial void LogPageAssessment(ILogger logger, string documentId, int pieces, string outcome, string category, string tier, int parties, double elapsedMs);

    public static Action<string> ObservePageAssessorFailures(ILogger logger) => failure => PageAssessorNoAnswer(logger, failure);

    [LoggerMessage(EventName = "PageAssessorNoAnswer", Level = LogLevel.Warning, Message = "Page assessor gave no answer ({Failure})")]
    private static partial void PageAssessorNoAnswer(ILogger logger, string failure);
}

using Aml.Core.Cases.Assessment;
using Aml.Core.PublicTextReading.Digest;

namespace Aml.Core.Cases.State;

public sealed record CaseWorkflow(bool LooksUpJudgments, bool SearchesWeb)
{
    public static readonly CaseWorkflow NoSources = new(false, false);

    public CaseStep StepAfter(AnalysisRecord revision) => revision switch
    {
        _ when revision.AwaitsNews() => CaseStep.ReadNews,
        _ when revision.Result.Alerts.All(alert => alert.PairResult != ScreeningAssessment.Review) => revision.Result.IsComplete() ? CaseStep.Decided : CaseStep.LeftToReviewer,
        { Result.JudgmentLookup: null } when LooksUpJudgments => CaseStep.LookUpJudgments,
        { Result.LatestSearch: null } when SearchesWeb => CaseStep.SearchWeb,
        _ => CaseStep.LeftToReviewer,
    };

    public bool MayGoOnFrom(AnalysisRecord revision, DateTimeOffset now) =>
        revision.Explanation.NewsNotRead() is UnreadNews.WaitOver
        || StepAfter(revision with { Result = revision.Result.AskedAgain(now) }) is CaseStep.ReadNews or CaseStep.LookUpJudgments or CaseStep.SearchWeb;
}

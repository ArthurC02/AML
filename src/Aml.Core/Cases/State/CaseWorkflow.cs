using Aml.Core.Cases.Assessment;

namespace Aml.Core.Cases.State;

public sealed record CaseWorkflow(bool LooksUpJudgments, bool SearchesWeb)
{
    public static readonly CaseWorkflow OnRequestOnly = new(false, false);

    public CaseStep StepAfter(AnalysisRecord revision) => revision switch
    {
        _ when revision.AwaitsNews() => CaseStep.ReadNews,
        _ when revision.Result.Alerts.All(alert => alert.PairResult != ScreeningAssessment.Review) => revision.Result.IsComplete() ? CaseStep.Decided : CaseStep.LeftToReviewer,
        { Result.JudgmentLookup: null } when LooksUpJudgments => CaseStep.LookUpJudgments,
        { Result.LatestSearch: null } when SearchesWeb => CaseStep.SearchWeb,
        _ => CaseStep.LeftToReviewer,
    };
}

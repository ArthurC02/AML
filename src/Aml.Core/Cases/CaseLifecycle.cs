using Aml.Core.Cases.Assessment;
using Aml.Core.IdentityAdjudication;
using Aml.Core.IdentityAdjudication.HardConflicts;

namespace Aml.Core.Cases;

public enum CaseStatus { Open, InReview, Closed }

public static class CaseLifecycle
{
    public static ScreeningAssessment Aggregate(CaseAnalysis a) =>
        IsIncomplete(a) ? ScreeningAssessment.NotEvaluated
        : a.Hits.Count == 0 ? ScreeningAssessment.NoHit
        : a.Hits.Max(h => h.PairResult);

    public static bool IsComplete(ScreeningAssessment caseResult) => caseResult != ScreeningAssessment.NotEvaluated;

    public static int? EffectiveRevision(ScreeningAssessment caseResult, int revision, int? current) =>
        IsComplete(caseResult) ? revision : current;

    public static CaseStatus AfterAnalysis(CaseAnalysis a, CaseStatus current) => Aggregate(a) switch
    {
        ScreeningAssessment.NotEvaluated => current,
        ScreeningAssessment.Hit or ScreeningAssessment.Review => CaseStatus.InReview,
        _ when EveryNoHitExcludedByARule(a) && RequestedDocuments.NotRead(a.RequestedDocuments) == 0 => CaseStatus.Closed,
        _ => CaseStatus.InReview,
    };

    public static bool StageAnswerMissing(CaseAnalysis a) =>
        a.Hits.Any(h => h.Conditions.Any(c => c.Status != Cases.Conditions.ConditionStatus.NotHit && c.Basis != Cases.Conditions.ConditionBasis.DocumentReading
            && c.ReasonCodes.Contains(PublicTextReading.Stages.Vote.StageVote.ReaderNoAnswer)));

    private static bool IsIncomplete(CaseAnalysis a) => a.NotEvaluatedProfiles.Count > 0 || a.UnreadCandidateRows is { Count: > 0 };

    private static bool EveryNoHitExcludedByARule(CaseAnalysis a) =>
        a.Hits.Where(h => h.PairResult == ScreeningAssessment.NoHit)
            .All(h => h.Identity.Decision == IdentityDecision.NoMatch
                && (HardConflictGate.ValidatedReasonCodes.Contains(h.Identity.HardConflict ?? "") || h.Identity.ReasonCodes is [SharedKernel.ReasonCodes.FsWeightNoMatch, ..]));
}

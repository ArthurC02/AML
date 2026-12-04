using Aml.Core.Assessment;
using Aml.Core.Identity;

namespace Aml.Core.Cases;

public enum CaseStatus { Open, InReview, Closed }

public static class CaseLifecycle
{
    // ScreeningAssessment is declared in precedence order, so the most severe pair result is the Max.
    public static ScreeningAssessment Aggregate(CaseAnalysis a) =>
        IsIncomplete(a) ? ScreeningAssessment.NotEvaluated
        : a.Hits.Count == 0 ? ScreeningAssessment.NoHit
        : a.Hits.Max(h => h.PairResult);

    /// <summary>A revision's analysis is complete unless its Case result is NOT_EVALUATED (no pair result is ever NOT_EVALUATED,
    /// so only <see cref="Aggregate"/> on an incomplete analysis gives it).</summary>
    public static bool IsComplete(ScreeningAssessment caseResult) => caseResult != ScreeningAssessment.NotEvaluated;

    public static int? EffectiveRevision(ScreeningAssessment caseResult, int revision, int? current) =>
        IsComplete(caseResult) ? revision : current;

    /// <summary>Status after a complete analysis (pipeline-api-and-batch.md#case-lifecycle).</summary>
    public static CaseStatus AfterAnalysis(CaseAnalysis a, CaseStatus current) => Aggregate(a) switch
    {
        ScreeningAssessment.NotEvaluated => current,
        ScreeningAssessment.Hit or ScreeningAssessment.Review => CaseStatus.InReview,
        _ when EveryNoHitExcludedByARule(a) => CaseStatus.Closed,
        _ => CaseStatus.InReview,
    };

    /// <summary>A configured stage model's answer is missing on some raised condition (HIT or UNKNOWN, with
    /// STAGE_READER_NO_ANSWER): a batch job retries before it writes (pipeline-api-and-batch.md#durable-batch-execution). A
    /// NOT_HIT condition keeps its indicator but is no reason to retry: the condition does not hold, so its stage is not one a reviewer acts on.
    /// Nor is a page person's: its stage was read when the page was (its FETCH_PAGE job retried), and the pinned reading cannot change.</summary>
    public static bool StageAnswerMissing(CaseAnalysis a) =>
        a.Hits.Any(h => h.Conditions.Any(c => c.Status != Screening.ConditionStatus.NotHit && c.Basis != Screening.ConditionBasis.PageReading
            && c.ReasonCodes.Contains(Screening.Stage.StageVote.ReaderNoAnswer)));

    private static bool IsIncomplete(CaseAnalysis a) => a.NotEvaluatedProfiles.Count > 0;

    // A validated hard conflict, or the match weight's guarded NO_MATCH (FS_WEIGHT_NO_MATCH), excludes the person.
    private static bool EveryNoHitExcludedByARule(CaseAnalysis a) =>
        a.Hits.Where(h => h.PairResult == ScreeningAssessment.NoHit)
            .All(h => h.Identity.Decision == IdentityDecision.NoMatch
                && (HardConflictGate.ValidatedReasonCodes.Contains(h.Identity.HardConflict ?? "") || h.Identity.ReasonCodes is [Shared.ReasonCodes.FsWeightNoMatch, ..]));
}

using Aml.Core.Cases.Assessment;
using Aml.Core.Cases.Conditions;
using Aml.Core.IdentityAdjudication;
using Aml.Core.PublicTextReading.Stages;
using Aml.Core.SharedKernel;

namespace Aml.Tests.Unit.Cases;

/// <summary>
/// docs/domain/screening-and-sources.md#leaning-of-a-review, a row per cell of its table and the list types beside it: the
/// leaning is a fact of the pair's assessment, its code among the reasons, and changes neither the result nor the priority.
/// </summary>
[Unit(typeof(AssessmentPolicy))]
public class ReviewLeaningTests
{
    private static IdentityResult Identity(IdentityDecision decision, bool against) =>
        new(new Dictionary<EvidenceGroup, Evidence>(), null, 6, decision,
            against ? [ReasonCodes.NoNonPrerequisiteSupport, ReasonCodes.EvidenceAgainstWithoutSupport] : [ReasonCodes.NoNonPrerequisiteSupport]);

    private static SourceCondition Condition(ListType type, ConditionStatus status) =>
        new(type, status, ConditionBasis.CategoryMapping, [], LegalStage.Unknown, null, SourceConditions.PolicyVersion, []);

    // The conditions as their types and, in the same order, their statuses.
    [Theory]
    [InlineData(IdentityDecision.Review, true, new[] { ListType.AdverseMedia }, new[] { ConditionStatus.Hit }, ScreeningAssessment.Review, ReviewPriority.Low, true)]
    [InlineData(IdentityDecision.Review, true, new[] { ListType.AdverseMedia }, new[] { ConditionStatus.Unknown }, ScreeningAssessment.Review, ReviewPriority.Low, true)]
    [InlineData(IdentityDecision.Review, true, new[] { ListType.AdverseMedia, ListType.Sanction }, new[] { ConditionStatus.Hit, ConditionStatus.NotHit }, ScreeningAssessment.Review, ReviewPriority.Low, true)]
    [InlineData(IdentityDecision.Review, true, new[] { ListType.AdverseMedia, ListType.Sanction }, new[] { ConditionStatus.Hit, ConditionStatus.Unknown }, ScreeningAssessment.Review, ReviewPriority.High, false)]
    [InlineData(IdentityDecision.Review, true, new[] { ListType.AdverseMedia, ListType.Pep }, new[] { ConditionStatus.Hit, ConditionStatus.Hit }, ScreeningAssessment.Review, ReviewPriority.Low, false)]
    [InlineData(IdentityDecision.Review, true, new[] { ListType.AdverseMedia, ListType.Rca }, new[] { ConditionStatus.Hit, ConditionStatus.Hit }, ScreeningAssessment.Review, ReviewPriority.Low, false)]
    [InlineData(IdentityDecision.Review, true, new[] { ListType.AdverseMedia, ListType.OtherOfficialList }, new[] { ConditionStatus.Hit, ConditionStatus.Unknown }, ScreeningAssessment.Review, ReviewPriority.Low, false)]
    [InlineData(IdentityDecision.Review, true, new[] { ListType.Sanction }, new[] { ConditionStatus.Hit }, ScreeningAssessment.Review, ReviewPriority.High, false)]
    [InlineData(IdentityDecision.Review, true, new[] { ListType.AdverseMedia }, new[] { ConditionStatus.NotHit }, ScreeningAssessment.NotApplicable, null, false)]
    [InlineData(IdentityDecision.Review, false, new[] { ListType.AdverseMedia }, new[] { ConditionStatus.Hit }, ScreeningAssessment.Review, ReviewPriority.Low, false)]
    [InlineData(IdentityDecision.ProbableMatch, true, new[] { ListType.AdverseMedia }, new[] { ConditionStatus.Hit }, ScreeningAssessment.Review, ReviewPriority.High, false)]
    // The note beside a MATCH: the pair is REVIEW only through its UNKNOWN condition, and an identity that is not REVIEW gives no leaning.
    [InlineData(IdentityDecision.Match, true, new[] { ListType.AdverseMedia }, new[] { ConditionStatus.Unknown }, ScreeningAssessment.Review, ReviewPriority.High, false)]
    public void Only_adverse_media_behind_a_REVIEW_with_evidence_against_leans(IdentityDecision decision, bool against, ListType[] types, ConditionStatus[] statuses,
        ScreeningAssessment result, ReviewPriority? priority, bool leans)
    {
        Assert.Equal(types.Length, statuses.Length);
        var pair = AssessmentPolicy.Assess([.. types.Zip(statuses, Condition)], Identity(decision, against));

        Assert.Equal((result, priority, leans, leans), (pair.Result, pair.Priority, pair.LeansNoMatch, pair.ReasonCodes.Contains(AssessmentPolicy.ReviewLeansNoMatch)));
    }
}

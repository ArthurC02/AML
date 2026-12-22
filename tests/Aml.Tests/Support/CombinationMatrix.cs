using Aml.Core.Cases.Assessment;
using Aml.Core.Cases.Conditions;
using Aml.Core.IdentityAdjudication;

namespace Aml.Tests;

/// <summary>docs/domain/screening-and-sources.md#combination-matrix, one row per cell.</summary>
public static class CombinationMatrix
{
    public static readonly IReadOnlyList<(ConditionStatus Condition, IdentityDecision Identity, ScreeningAssessment Pair)> Table =
    [
        (ConditionStatus.Hit, IdentityDecision.NoMatch, ScreeningAssessment.NoHit),
        (ConditionStatus.Hit, IdentityDecision.Review, ScreeningAssessment.Review),
        (ConditionStatus.Hit, IdentityDecision.ProbableMatch, ScreeningAssessment.Review),
        (ConditionStatus.Hit, IdentityDecision.Match, ScreeningAssessment.Hit),
        (ConditionStatus.NotHit, IdentityDecision.NoMatch, ScreeningAssessment.NotApplicable),
        (ConditionStatus.NotHit, IdentityDecision.Review, ScreeningAssessment.NotApplicable),
        (ConditionStatus.NotHit, IdentityDecision.ProbableMatch, ScreeningAssessment.NotApplicable),
        (ConditionStatus.NotHit, IdentityDecision.Match, ScreeningAssessment.NotApplicable),
        (ConditionStatus.Unknown, IdentityDecision.Review, ScreeningAssessment.Review),
        (ConditionStatus.Unknown, IdentityDecision.ProbableMatch, ScreeningAssessment.Review),
        (ConditionStatus.Unknown, IdentityDecision.NoMatch, ScreeningAssessment.NoHit),
        (ConditionStatus.Unknown, IdentityDecision.Match, ScreeningAssessment.Review),
    ];

    public static TheoryData<ConditionStatus, IdentityDecision, ScreeningAssessment> Cells =>
        new(Table.Select(c => new TheoryDataRow<ConditionStatus, IdentityDecision, ScreeningAssessment>(c.Condition, c.Identity, c.Pair)));
}

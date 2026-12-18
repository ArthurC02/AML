using Aml.Core.Cases.Conditions;
using Aml.Core.IdentityAdjudication;

namespace Aml.Core.Cases.Assessment;

/// <summary>Declaration order is the case-level precedence, lowest first.</summary>
public enum ScreeningAssessment { NotApplicable, NoHit, Review, Hit, NotEvaluated }

public enum ReviewPriority { High, Normal, Low }

public sealed record PairAssessment(ScreeningAssessment Result, ReviewPriority? Priority, IReadOnlyList<string> ReasonCodes);

/// <summary>
/// The one wording of a result (docs/feature/pipeline-api-and-batch.md#result-labels): exactly three labels, the user's
/// words (2026-12-09); NO_HIT and NOT_APPLICABLE share 不符合, the code beside it tells them apart.
/// </summary>
public static class ResultLabels
{
    public const string Match = "符合";
    public const string NoMatch = "不符合";
    public const string Review = "待審核";

    /// <summary>A REVIEW that leans toward NO_MATCH (user, 2026-12-18): still REVIEW, worded so; its code stays REVIEW.</summary>
    public const string ReviewLeaningNoMatch = $"{NoMatch}（{Review}）";

    public static readonly IReadOnlyList<string> InOrder = [Match, Review, NoMatch];

    /// <summary>A pair's result: <see cref="ReviewLeaningNoMatch"/> where its reasons carry the leaning, else <see cref="Of(ScreeningAssessment)"/>.</summary>
    public static string Of(ScreeningAssessment result, IReadOnlyList<string> pairReasonCodes) =>
        result == ScreeningAssessment.Review && pairReasonCodes.Contains(AssessmentPolicy.ReviewLeansNoMatch) ? ReviewLeaningNoMatch : Of(result);

    // No discard arm: a new enum value fails the build (CS8509); a value outside the enum throws SwitchExpressionException.
#pragma warning disable CS8524
    public static string Of(ScreeningAssessment result) => result switch
    {
        ScreeningAssessment.Hit => Match,
        ScreeningAssessment.NoHit or ScreeningAssessment.NotApplicable => NoMatch,
        ScreeningAssessment.Review or ScreeningAssessment.NotEvaluated => Review,
    };
#pragma warning restore CS8524
}

/// <summary>
/// docs/feature/pipeline-api-and-batch.md#combination-matrix, the same for every list type: no blanket human review for
/// Sanction, PEP or RCA (user, 2026-11-27).
/// </summary>
public static class AssessmentPolicy
{
    public const string SourceConditionUnknown = "SOURCE_CONDITION_UNKNOWN";
    public const string AttachedNewsDisagreesWithProfile = "ATTACHED_NEWS_DISAGREES_WITH_PROFILE";
    public const string ReviewLeansNoMatch = "REVIEW_LEANS_NO_MATCH";

    public static ScreeningAssessment Combine(ConditionStatus status, IdentityDecision identity) => status switch
    {
        ConditionStatus.NotHit => ScreeningAssessment.NotApplicable,
        ConditionStatus.Hit when identity == IdentityDecision.Match => ScreeningAssessment.Hit,
        _ => identity == IdentityDecision.NoMatch ? ScreeningAssessment.NoHit : ScreeningAssessment.Review,
    };

    public static PairAssessment Assess(IReadOnlyList<SourceCondition> conditions, IdentityResult identity)
    {
        var reasons = new List<string>();
        var result = conditions.Count == 0
            ? ScreeningAssessment.NotApplicable
            : conditions.Max(c => Combine(c.Status, identity.Decision));
        if (conditions.Any(c => c.Status == ConditionStatus.Unknown)) reasons.Add(SourceConditionUnknown);

        var newsDisagrees = NewsDisagreesWithProfile(identity);
        if (newsDisagrees) reasons.Add(AttachedNewsDisagreesWithProfile);
        if (result == ScreeningAssessment.Review && LeansNoMatch(conditions, identity)) reasons.Add(ReviewLeansNoMatch);
        return new PairAssessment(result, result == ScreeningAssessment.Review ? Priority(identity, conditions, newsDisagrees) : null, reasons);
    }

    /// <summary>The news may be about someone else: the decision stands on the Profile's fields, and the pair is not first in line.</summary>
    public static bool NewsDisagreesWithProfile(IdentityResult identity) =>
        identity.Evidence.Values.Any(e => e is { Group: SharedKernel.EvidenceGroup.StatedBirthDate or SharedKernel.EvidenceGroup.StatedGender, Status: SharedKernel.ComparisonStatus.Uncertain }
            && e.Detail is SharedKernel.ReasonCodes.NewsBirthDateDifference or SharedKernel.ReasonCodes.NewsGenderDifference);

    private static bool IsRaised(SourceCondition c) => c.Status != ConditionStatus.NotHit;

    /// <summary>docs/domain/screening-and-sources.md#leaning-of-a-review: concludes nothing; result and priority stay.</summary>
    private static bool LeansNoMatch(IReadOnlyList<SourceCondition> conditions, IdentityResult identity) =>
        identity.Decision == IdentityDecision.Review && identity.ReasonCodes.Contains(SharedKernel.ReasonCodes.EvidenceAgainstWithoutSupport)
        && conditions.Any(IsRaised) && conditions.Where(IsRaised).All(c => c.Type == ListType.AdverseMedia);

    private static ReviewPriority Priority(IdentityResult identity, IReadOnlyList<SourceCondition> conditions, bool newsDisagrees) =>
        identity.Decision == IdentityDecision.Match || conditions.Any(c => c.Type == ListType.Sanction && IsRaised(c)) ? ReviewPriority.High
        : identity.Decision == IdentityDecision.ProbableMatch ? newsDisagrees ? ReviewPriority.Normal : ReviewPriority.High
        : identity.Stage3Row == Stage3Rows.PartialSupport ? ReviewPriority.Normal
        : ReviewPriority.Low;
}

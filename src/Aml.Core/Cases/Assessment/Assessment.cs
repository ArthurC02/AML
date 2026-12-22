using Aml.Core.Cases.Conditions;
using Aml.Core.IdentityAdjudication;

namespace Aml.Core.Cases.Assessment;

/// <summary>Declaration order is the case-level precedence, lowest first.</summary>
public enum ScreeningAssessment { NotApplicable, NoHit, Review, Hit, NotEvaluated }

public enum ReviewPriority { High, Normal, Low }

/// <summary>docs/domain/screening-and-sources.md#leaning-of-a-review: only ever beside REVIEW.</summary>
public enum Leaning { None, TowardNoMatch, TowardMatch }

public sealed record PairAssessment(ScreeningAssessment Result, ReviewPriority? Priority, IReadOnlyList<string> ReasonCodes, Leaning Leaning);

/// <summary>
/// docs/feature/pipeline-api-and-batch.md#combination-matrix, the same for every list type: no blanket human review for
/// Sanction, PEP or RCA (user, 2026-11-27).
/// </summary>
public static class AssessmentPolicy
{
    public const string SourceConditionUnknown = "SOURCE_CONDITION_UNKNOWN";
    public const string AttachedNewsDisagreesWithProfile = "ATTACHED_NEWS_DISAGREES_WITH_PROFILE";
    public const string ReviewLeansNoMatch = "REVIEW_LEANS_NO_MATCH";
    public const string ReviewLeansMatch = "REVIEW_LEANS_MATCH";
    public const string SubjectKeyDataMissing = "SUBJECT_KEY_DATA_MISSING";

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
        var leaning = result == ScreeningAssessment.Review ? LeaningOf(conditions, identity) : Leaning.None;
        if (LeaningCode(leaning) is { } code) reasons.Add(code);
        // docs/domain/screening-and-sources.md#insufficient-data-of-a-review
        if (result == ScreeningAssessment.Review && identity.Decision != IdentityDecision.Match && identity.MissingKeyFields is not null) reasons.Add(SubjectKeyDataMissing);
        return new PairAssessment(result, result == ScreeningAssessment.Review ? Priority(identity, conditions, newsDisagrees) : null, reasons, leaning);
    }

    public static string? LeaningCode(Leaning leaning) => leaning switch
    {
        Leaning.TowardNoMatch => ReviewLeansNoMatch,
        Leaning.TowardMatch => ReviewLeansMatch,
        _ => null,
    };

    /// <summary>The news may be about someone else: the decision stands on the Profile's fields, and the pair is not first in line.</summary>
    public static bool NewsDisagreesWithProfile(IdentityResult identity) =>
        identity.Evidence.Values.Any(e => e is { Group: SharedKernel.EvidenceGroup.StatedBirthDate or SharedKernel.EvidenceGroup.StatedGender, Status: SharedKernel.ComparisonStatus.Uncertain }
            && e.Detail is SharedKernel.ReasonCodes.NewsBirthDateDifference or SharedKernel.ReasonCodes.NewsGenderDifference);

    private static bool IsRaised(SourceCondition c) => c.Status != ConditionStatus.NotHit;

    /// <summary>docs/domain/screening-and-sources.md#leaning-of-a-review: concludes nothing; result and priority stay.</summary>
    private static Leaning LeaningOf(IReadOnlyList<SourceCondition> conditions, IdentityResult identity) =>
        identity.StrongWithoutConcludingRule ? Leaning.TowardMatch
        : identity.Decision != IdentityDecision.Review ? Leaning.None
        : identity.ReasonCodes.Contains(SharedKernel.ReasonCodes.EvidenceAgainstWithoutSupport)
            && conditions.Any(IsRaised) && conditions.Where(IsRaised).All(c => c.Type == ListType.AdverseMedia) ? Leaning.TowardNoMatch
        : Leaning.None;

    private static ReviewPriority Priority(IdentityResult identity, IReadOnlyList<SourceCondition> conditions, bool newsDisagrees) =>
        identity.Decision == IdentityDecision.Match || conditions.Any(c => c.Type == ListType.Sanction && IsRaised(c)) ? ReviewPriority.High
        : identity.Decision == IdentityDecision.ProbableMatch ? newsDisagrees ? ReviewPriority.Normal : ReviewPriority.High
        : identity.Stage3Row == Stage3Rows.PartialSupport ? ReviewPriority.Normal
        : ReviewPriority.Low;
}

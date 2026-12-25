using Aml.Core.Cases.Conditions;
using Aml.Core.IdentityAdjudication;

namespace Aml.Core.Cases.Assessment;

public enum ScreeningAssessment { NotApplicable, NoHit, Review, Hit, NotEvaluated }

public enum ReviewPriority { High, Normal, Low }

public enum Leaning { None, TowardNoMatch, TowardMatch }

public sealed record PairAssessment(ScreeningAssessment Result, ReviewPriority? Priority, IReadOnlyList<string> ReasonCodes, Leaning Leaning);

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
        var result = conditions.Max(c => Combine(c.Status, identity.Decision));
        if (conditions.Any(c => c.Status == ConditionStatus.Unknown)) reasons.Add(SourceConditionUnknown);

        var newsDisagrees = NewsDisagreesWithProfile(identity);
        if (newsDisagrees) reasons.Add(AttachedNewsDisagreesWithProfile);
        var leaning = result == ScreeningAssessment.Review ? LeaningOf(conditions, identity) : Leaning.None;
        if (LeaningCode(leaning) is { } code) reasons.Add(code);
        if (result == ScreeningAssessment.Review && identity.Decision != IdentityDecision.Match && identity.MissingKeyFields is not null) reasons.Add(SubjectKeyDataMissing);
        return new PairAssessment(result, result == ScreeningAssessment.Review ? Priority(identity, conditions, newsDisagrees) : null, reasons, leaning);
    }

    public static string? LeaningCode(Leaning leaning) => leaning switch
    {
        Leaning.TowardNoMatch => ReviewLeansNoMatch,
        Leaning.TowardMatch => ReviewLeansMatch,
        _ => null,
    };

    public static bool NewsDisagreesWithProfile(IdentityResult identity) =>
        identity.Evidence.Values.Any(e => e is { Group: SharedKernel.EvidenceGroup.StatedBirthDate or SharedKernel.EvidenceGroup.StatedGender, Status: SharedKernel.ComparisonStatus.Uncertain }
            && e.Detail is SharedKernel.ReasonCodes.NewsBirthDateDifference or SharedKernel.ReasonCodes.NewsGenderDifference);

    private static bool IsRaised(SourceCondition c) => c.Status != ConditionStatus.NotHit;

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

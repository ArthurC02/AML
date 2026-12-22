namespace Aml.Core.Cases.Assessment;

/// <summary>The one wording of a result (docs/domain/screening-and-sources.md#result-labels): exactly three labels, the user's
/// words (2026-12-09); NO_HIT and NOT_APPLICABLE share 不符合, the code beside it tells them apart.</summary>
public static class ResultLabels
{
    public const string Match = "符合";
    public const string NoMatch = "不符合";
    public const string Review = "待審核";

    /// <summary>A REVIEW that leans: still REVIEW, worded so (NO_MATCH: user, 2026-12-18; MATCH: the session's reading, 2026-12-21).</summary>
    public const string ReviewLeaningNoMatch = $"{NoMatch}（{Review}）";
    public const string ReviewLeaningMatch = $"{Match}（{Review}）";

    public static readonly IReadOnlyList<string> InOrder = [Match, Review, NoMatch];

    /// <summary>A pair's result: a REVIEW that leans worded by its leaning, else <see cref="Of(ScreeningAssessment)"/>.</summary>
    public static string Of(ScreeningAssessment result, Leaning leaning) => (result, leaning) switch
    {
        (ScreeningAssessment.Review, Leaning.TowardNoMatch) => ReviewLeaningNoMatch,
        (ScreeningAssessment.Review, Leaning.TowardMatch) => ReviewLeaningMatch,
        _ => Of(result),
    };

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

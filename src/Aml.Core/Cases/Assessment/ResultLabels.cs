namespace Aml.Core.Cases.Assessment;

public static class ResultLabels
{
    public const string Match = "符合";
    public const string NoMatch = "不符合";
    public const string Review = "待審核";

    public const string ReviewLeaningNoMatch = $"{NoMatch}（{Review}）";
    public const string ReviewLeaningMatch = $"{Match}（{Review}）";

    public static readonly IReadOnlyList<string> InOrder = [Match, Review, NoMatch];

    public static string Of(ScreeningAssessment result, Leaning leaning) => (result, leaning) switch
    {
        (ScreeningAssessment.Review, Leaning.TowardNoMatch) => ReviewLeaningNoMatch,
        (ScreeningAssessment.Review, Leaning.TowardMatch) => ReviewLeaningMatch,
        _ => Of(result),
    };

#pragma warning disable CS8524
    public static string Of(ScreeningAssessment result) => result switch
    {
        ScreeningAssessment.Hit => Match,
        ScreeningAssessment.NoHit or ScreeningAssessment.NotApplicable => NoMatch,
        ScreeningAssessment.Review or ScreeningAssessment.NotEvaluated => Review,
    };
#pragma warning restore CS8524
}

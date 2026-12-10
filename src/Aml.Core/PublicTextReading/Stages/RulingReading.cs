namespace Aml.Core.PublicTextReading.Stages;

/// <summary>
/// What a judgment, or a court's press release of its ruling, says of one person: <see cref="RulingForm.Parse"/> reads the
/// text once; the first of <see cref="Readers"/> that speaks gives the stage.
/// </summary>
/// <remarks>
/// ponytail: not read: a co-defendant's clause after the person's in the same sentence (read as the person's), and
/// anything after the order that overturns it (the order wins).
/// </remarks>
internal static class RulingReading
{
    internal static RulingResult Read(string news, IReadOnlyList<string> names) =>
        RulingForm.Parse(news, names) is { } text && DecisionList.FirstOf(Readers, text) is var first
            ? new(true, first?.Stage, text.Defendant, first?.Code)
            : default;

    internal static IReadOnlyList<(string Code, LegalStage? Stage)> Trace(string news, IReadOnlyList<string> names) =>
        RulingForm.Parse(news, names) is { } text ? DecisionList.AllOf(Readers, text) : [];

    internal static bool IsCourtRelease(string news) => RulingForm.IsCourtRelease(news);

    // The order of this list is the precedence.
    private static readonly StageRule<RulingText>[] Readers =
    [
        new(StageBasis.OrderUnderHeading, RulingRules.OrderUnderHeading), new(StageBasis.ReleaseWholeText, RulingRules.WholeRelease), new(StageBasis.ProceedsConfiscated, RulingRules.ProceedsConfiscated),
        new(StageBasis.SentencedByRowNumber, RulingRules.SentencedByRowNumber),
    ];
}

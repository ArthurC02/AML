using Aml.Core.PublicTextReading.Stages.Forms;

namespace Aml.Core.PublicTextReading.Stages.Rules;

internal static class RulingReading
{
    internal static RulingResult Read(string news, IReadOnlyList<string> names) =>
        RulingForm.Parse(news, names) is { } text && DecisionList.FirstOf(Readers, text) is var first
            ? new(true, first?.Stage, text.Defendant, first?.Code)
            : default;

    private static readonly StageRule<RulingText>[] Readers =
    [
        new(StageBasis.OrderUnderHeading, RulingRules.OrderUnderHeading), new(StageBasis.ReleaseWholeText, RulingRules.WholeRelease), new(StageBasis.ProceedsConfiscated, RulingRules.ProceedsConfiscated),
        new(StageBasis.SentencedByRowNumber, RulingRules.SentencedByRowNumber),
    ];
}

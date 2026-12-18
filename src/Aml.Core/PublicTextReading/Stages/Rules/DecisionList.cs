namespace Aml.Core.PublicTextReading.Stages.Rules;

internal static class DecisionList
{
    internal static (LegalStage Stage, string Code)? FirstOf<T>(StageRule<T>[] rules, T text)
    {
        (LegalStage Stage, string Code)? first = null;
        for (var i = 0; i < rules.Length && first is null; i++) first = rules[i].Read(text) is { } stage ? (stage, rules[i].Code) : null;
        return first;
    }
}

using Aml.Core.PublicTextReading.Stages.Wording;
using Aml.Core.SharedKernel.TextCleaning;

namespace Aml.Core.PublicTextReading.NewsModels.Asking.Questions;

internal static class CourtOrder
{
    internal static int Heading(List<string> sentences) =>
        sentences.FindIndex(s => TextSpacing.RemoveWhiteSpace(s) == StageGlossary.OrderHeadingWord);

    internal static List<int> Defendants(List<string> sentences, IReadOnlyList<TaggedEntity> entities, bool release)
    {
        var order = Heading(sentences);
        if (order < 0 && release)
            return [.. Enumerable.Range(0, entities.Count).Where(i => entities[i].IsSuspect && entities[i].Forms.Any(f => sentences.Any(s => AsDefendant(s, f))))];
        return [.. Enumerable.Range(0, entities.Count).Where(i => entities[i].IsSuspect
            && sentences.Take(Math.Max(order, 0)).Any(entities[i].WrittenIn))];
    }

    private static bool AsDefendant(string s, string form) =>
        WordPlaces.Every(s, StageGlossary.Defendant + form, StringComparison.Ordinal).Any(at => !TriedElsewhere(s, at));

    private static bool TriedElsewhere(string s, int at) => at >= 2 && s.AsSpan(at - 2, 2) is CourtOrderWords.SameCase or CourtOrderWords.OtherCase;
}

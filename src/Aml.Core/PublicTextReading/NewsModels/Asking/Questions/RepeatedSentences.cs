using Aml.Core.SharedKernel.TextCleaning;
using static Aml.Core.PublicTextReading.NewsModels.Asking.Questions.EventQuestions;

namespace Aml.Core.PublicTextReading.NewsModels.Asking.Questions;

/// <summary>Answers pooled over repeated sentences (watchlist-and-adverse-information.md#paired-evidence-opt-in).</summary>
internal static class RepeatedSentences
{
    private const int Kept = 2;

    internal static List<IReadOnlyDictionary<string, float>> Pool(IReadOnlyList<Question> asked, IReadOnlyList<IReadOnlyDictionary<string, float>> answers)
    {
        var texts = asked.Select(q => TextSpacing.RemoveWhiteSpace(q.Sentence)).ToArray();
        var chosen = answers.SelectMany((labels, i) => labels.Select(x => (I: i, Label: x.Key, P: x.Value)))
            .GroupBy(x => (asked[x.I].Entity, x.Label, asked[x.I].Whole, asked[x.I].CaseOnly, texts[x.I]))
            .Select(g => g.Aggregate((best, x) => best.P >= x.P ? best : x));
        var output = answers.Select(_ => new Dictionary<string, float>()).ToArray();
        foreach (var (i, label, p) in chosen.GroupBy(x => (asked[x.I].Entity, x.Label, asked[x.I].Whole, asked[x.I].CaseOnly))
                     .SelectMany(g => g.OrderByDescending(x => x.P).ThenBy(x => x.I).Take(Kept)))
            output[i][label] = p;
        return [.. output];
    }
}

using Aml.Core.PublicTextReading.NewsModels.Asking.EvidenceModels;
using Aml.Core.PublicTextReading.NewsModels.EvidenceTerms;
using static Aml.Core.PublicTextReading.NewsModels.Asking.Questions.EventQuestions;

namespace Aml.Core.PublicTextReading.NewsModels.CrossSentence;

internal static class EarlierContext
{
    internal const int MinForm = 2, MaxBack = 4, Labels = EventLabels.WithoutLast;
    private const string Joint = "。";

    internal static string? Earlier(IReadOnlyList<string> lines, IReadOnlyDictionary<string, int> once, string form, string line)
    {
        int j = once.GetValueOrDefault(line, -1);
        if (j < 0 || form.Length < MinForm) return null;
        if (line.Contains(form, StringComparison.OrdinalIgnoreCase) || j == 0) return null;
        int distance = Enumerable.Range(Math.Max(0, j - MaxBack), j - Math.Max(0, j - MaxBack)).Reverse()
            .Where(i => lines[i].Contains(form, StringComparison.OrdinalIgnoreCase)).Select(i => j - i).FirstOrDefault();
        int begin = j - Math.Max(1, distance);
        return string.Join(Joint, lines.Skip(begin).Take(j - begin));
    }

    internal static Dictionary<(string Form, string Sentence), float[]>? Read(IReadOnlyList<string> lines, IEnumerable<Question> questions, IEventEvidenceModels models)
    {
        var once = lines.Select((s, j) => (s, j)).GroupBy(x => x.s).Where(g => g.Count() == 1).ToDictionary(g => g.Key, g => g.First().j);
        var answers = questions.Select(q => (q.Form, q.Sentence)).Distinct().Select(key => (key, earlier: Earlier(lines, once, key.Form, key.Sentence)))
            .Where(x => x.earlier != null).Select(x => (x.key, values: models.InEarlierContext(x.key.Form, x.key.Sentence, x.earlier!)))
            .Where(x => x.values != null).ToList();
        return answers.Any(x => x.values!.Length != Labels) ? null : answers.ToDictionary(x => x.key, x => x.values!);
    }
}

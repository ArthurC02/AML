using Aml.Core.PublicTextReading.NewsModels.Asking.Questions;
using Aml.Core.PublicTextReading.Sentences;

namespace Aml.Core.PublicTextReading.NewsModels.Participants.Words;

internal readonly record struct PersonSpan(int Person, string Form, int Start)
{
    internal int End => Start + Form.Length;

    internal static (int Person, string Form)[] FormsOfOnePerson(IReadOnlyList<TaggedEntity> people) =>
        [.. people.SelectMany((e, a) => e.Forms.Where(f => f.Length > 1).Distinct().Select(f => (a, f)))
            .GroupBy(t => t.f, StringComparer.OrdinalIgnoreCase).Where(g => g.Count() == 1).Select(g => g.First())];

    internal static IEnumerable<PersonSpan> Within(string s, (int Person, string Form)[] forms) =>
        forms.SelectMany(t => SentenceText.Occurrences(s, t.Form, StringComparison.OrdinalIgnoreCase).Select(i => new PersonSpan(t.Person, t.Form, i)))
            .OrderBy(t => t.Start).ThenByDescending(t => t.End);

    internal static List<PersonSpan> KeptApart(IEnumerable<PersonSpan> ordered)
    {
        var kept = new List<PersonSpan>();
        foreach (var span in ordered.Where(t => kept.Count == 0 || t.Start >= kept[^1].End)) kept.Add(span);
        return kept;
    }
}

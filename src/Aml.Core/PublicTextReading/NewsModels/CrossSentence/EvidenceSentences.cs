using System.Text.RegularExpressions;
using Aml.Core.PublicTextReading.NewsModels.Asking.Questions;
using Aml.Core.PublicTextReading.NewsModels.EvidenceTerms;
using Aml.Core.PublicTextReading.ProcedureEvents;
using static Aml.Core.PublicTextReading.NewsModels.Asking.Questions.EventQuestions;

namespace Aml.Core.PublicTextReading.NewsModels.CrossSentence;

internal static class EvidenceSentences
{
    internal const float Answered = .01f;
    private const string Suspect = "PER-Suspect";

    internal static List<(int Person, int SentenceIndex)>? Of(EventRoster roster, IReadOnlyDictionary<(string Form, string Sentence), float[]> context)
    {
        if (roster.Questions.Count != roster.Answers.Count) return null;
        var (lines, people) = (roster.Sentences, roster.Entities);
        var phase = CasePhases.Of(lines, people);
        var asked = roster.Questions.Zip(roster.Answers).ToLookup(t => t.First.Sentence);
        var written = lines.CountBy(l => l).ToDictionary();
        return [.. Enumerable.Range(0, lines.Count).Where(j => written[lines[j]] == 1)
            .Where(j => phase[j] > 0 || Triggered(lines[j]) || asked[lines[j]].Any(t => HasAnswer(t.First, t.Second, context)))
            .SelectMany(j => Persons(lines[j], people, [.. asked[lines[j]].Select(t => t.First.Entity)]).Select(a => (a, j)))];
    }

    private static bool Triggered(string line) => EventTriggers.Placed(line).Any(t => SentenceMarks.Kinds.Contains(t.Type.ToString()));

    private static bool HasAnswer(Question q, IReadOnlyDictionary<string, float> answer, IReadOnlyDictionary<(string Form, string Sentence), float[]> context) =>
        EventLabels.All.Any(h => answer.GetValueOrDefault(h) >= Answered)
            || (context.TryGetValue((q.Form, q.Sentence), out var extra) && extra.Take(EventLabels.All.Count).Any(v => v >= Answered));

    private static IEnumerable<int> Persons(string line, IReadOnlyList<TaggedEntity> people, HashSet<int> asked) =>
        Enumerable.Range(0, people.Count).Where(a => asked.Contains(a) || (people[a].Role == Suspect && Named(line, people[a])));

    private static bool Named(string line, TaggedEntity person) =>
        person.Forms.Where(f => f.Length > 1).Any(f => Regex.IsMatch(line, Regex.Escape(f), RegexOptions.IgnoreCase | RegexOptions.CultureInvariant));
}

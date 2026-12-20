using System.Text.RegularExpressions;
using Aml.Core.PublicTextReading.NewsModels.Asking.Questions;
using Aml.Core.PublicTextReading.NewsModels.EvidenceTerms;
using Aml.Core.PublicTextReading.ProcedureEvents;
using static Aml.Core.PublicTextReading.NewsModels.Asking.Questions.EventQuestions;

namespace Aml.Core.PublicTextReading.NewsModels.CrossSentence;

/// <summary>The (person, sentence) pairs the cross-sentence readers are asked about
/// (watchlist-and-adverse-information.md#cross-sentence-inputs).</summary>
internal static class EvidenceSentences
{
    internal const float Answered = .01f;
    private const string Suspect = "PER-Suspect";

    /// <summary>In each sentence written once, the pool (its suspects and the persons asked there) when a trigger of a label's
    /// kind is there, a pool person's answer or context answer reaches .01, or the sentence speaks of an earlier time or case: each
    /// pool person asked there or named there, ascending. Null when the answers are not one a question.</summary>
    internal static List<(int Person, int SentenceIndex)>? Of(IReadOnlyList<string> lines, IReadOnlyList<TaggedEntity> people, IReadOnlyList<Question> q,
        IReadOnlyList<IReadOnlyDictionary<string, float>> raw, IReadOnlyDictionary<(string Form, string Sentence), float[]> context)
    {
        if (q.Count != raw.Count) return null;
        var phase = CasePhases.Of(lines, people);
        var index = q.Select((u, i) => (u, i)).ToLookup(t => t.u.Sentence);
        var written = lines.CountBy(l => l).ToDictionary();
        return [.. Enumerable.Range(0, lines.Count).Where(j => written[lines[j]] == 1)
            .SelectMany(j => Persons(lines[j], phase[j], people, [.. index[lines[j]]], raw, context).Select(a => (a, j)))];
    }

    private static IEnumerable<int> Persons(string line, int phase, IReadOnlyList<TaggedEntity> people, (Question u, int i)[] asked,
        IReadOnlyList<IReadOnlyDictionary<string, float>> raw, IReadOnlyDictionary<(string Form, string Sentence), float[]> context)
    {
        var pool = Enumerable.Range(0, people.Count).Where(a => people[a].Role == Suspect || asked.Any(t => t.u.Entity == a)).ToArray();
        var kinds = SentenceMarks.Kinds;
        var triggered = EventTriggers.Placed(line).Any(t => kinds.Contains(t.Type.ToString()));
        var answered = asked.Any(t => EventLabels.All.Any(h => raw[t.i].GetValueOrDefault(h) >= Answered)
            || (context.TryGetValue((t.u.Form, t.u.Sentence), out var extra) && extra.Take(EventLabels.All.Count).Any(v => v >= Answered)));
        if (pool.Length == 0 || !(triggered || answered || phase > 0)) return [];
        return pool.Where(a => asked.Any(t => t.u.Entity == a) || Named(line, people[a]));
    }

    private static bool Named(string line, TaggedEntity person) =>
        person.Forms.Where(f => f.Length > 1).Any(f => Regex.IsMatch(line, Regex.Escape(f), RegexOptions.IgnoreCase | RegexOptions.CultureInvariant));
}

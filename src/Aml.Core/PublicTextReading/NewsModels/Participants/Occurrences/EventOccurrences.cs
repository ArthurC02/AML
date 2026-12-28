using Aml.Core.PublicTextReading.NewsModels.Asking.Questions;
using Aml.Core.PublicTextReading.NewsModels.EvidenceTerms;
using Aml.Core.PublicTextReading.NewsModels.Participants.Words;
using Aml.Core.PublicTextReading.Sentences;

namespace Aml.Core.PublicTextReading.NewsModels.Participants.Occurrences;

internal sealed class EventOccurrences
{
    private readonly Dictionary<string, int> once;
    private readonly Word[][] words;

    private EventOccurrences(EventRoster roster, SentencePositions positions)
    {
        Roster = roster;
        Positions = positions;
        var sentences = roster.Sentences;
        once = sentences.Select((line, j) => (line, j)).GroupBy(t => t.line).ToDictionary(t => t.Key, t => t.Count() == 1 ? t.First().j : -1);
        Located = [.. roster.Entities.Select(e => sentences.Select((s, j) => (s, j))
            .Where(t => e.Forms.Any(f => f.Length > 1 && t.s.Contains(f, StringComparison.OrdinalIgnoreCase))).Select(t => t.j).ToArray())];
        Mentions = [.. roster.Entities.Select((e, a) => Located[a].SelectMany(j => e.Forms.Where(f => f.Length > 1)
            .SelectMany(f => SentenceText.Occurrences(sentences[j], f, StringComparison.OrdinalIgnoreCase)).Select(i => positions.Position(j, i))).Distinct().Order().ToArray())];
        words = [.. sentences.Select(l => WordClasses.Of(l, roster.Entities).ToArray())];
    }

    internal EventRoster Roster { get; }
    internal SentencePositions Positions { get; }
    internal int[][] Located { get; }
    internal int[][] Mentions { get; }

    internal static List<EventOccurrence> Of(EventRoster roster, SentencePositions positions)
    {
        var reading = new EventOccurrences(roster, positions);
        var asked = Enumerable.Range(0, roster.Questions.Count).ToLookup(i => roster.Questions[i].Sentence);
        var sentences = asked.Select(t => t.Key).Concat(roster.Sentences.Where(t => !asked.Contains(t)).Distinct())
            .Select(s => new OccurrenceSentence(reading, s, [.. asked[s]])).ToList();
        EvidenceBounds.Require((long)sentences.Sum(s => s.Count) * roster.Entities.Count, EvidenceBounds.MaxOccurrenceRows);
        return [.. from s in sentences
                   from k in Enumerable.Range(0, EventLabels.WithoutLast)
                   from anchor in s.Anchors(k)
                   let place = OccurrenceAnchor.Of(s, k, anchor)
                   let rows = Enumerable.Range(0, roster.Entities.Count).Select(a => OccurrenceRow.Of(s, place, a)).ToArray()
                   select new EventOccurrence(s.Index, k, s.Asks, rows, anchor, place.End)];
    }

    internal int Index(string s) => once.GetValueOrDefault(s, -1);

    internal Word[] Words(string s)
    {
        var (sentences, j) = (Roster.Sentences, Index(s));
        var stream = new List<Word>();
        if (j > 0) stream.AddRange([.. words[j - 1].Select(t => t with { At = t.At - sentences[j - 1].Length - 2 }), new(-1, WordClasses.Boundary, -1)]);
        stream.AddRange(j >= 0 ? words[j] : WordClasses.Of(s, Roster.Entities));
        if (j >= 0 && j + 1 < sentences.Count) stream.AddRange([new(s.Length, WordClasses.Boundary, -1), .. words[j + 1].Select(t => t with { At = t.At + s.Length + 1 })]);
        return [.. stream.OrderBy(t => t.At)];
    }
}

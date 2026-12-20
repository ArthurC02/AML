using Aml.Core.PublicTextReading.NewsModels.EvidenceTerms;
using Aml.Core.PublicTextReading.NewsModels.Participants.Words;

namespace Aml.Core.PublicTextReading.NewsModels.Participants.Occurrences;

/// <summary>Every occurrence of the reading: the asked sentences in the order first asked, then the others once each
/// (watchlist-and-adverse-information.md#paired-evidence-opt-in).</summary>
internal sealed class EventOccurrences
{
    private readonly EventRoster roster;
    private readonly SentencePositions positions;
    private readonly Dictionary<string, int> once;
    private readonly EntityPlaces places;
    private readonly Word[][] words;

    private EventOccurrences(EventRoster roster, SentencePositions positions)
    {
        this.roster = roster;
        this.positions = positions;
        var sentences = roster.Sentences;
        once = sentences.Select((line, j) => (line, j)).GroupBy(t => t.line).ToDictionary(t => t.Key, t => t.Count() == 1 ? t.First().j : -1);
        int[][] located = [.. roster.Entities.Select(e => sentences.Select((s, j) => (s, j))
            .Where(t => e.Forms.Any(f => f.Length > 1 && t.s.Contains(f, StringComparison.OrdinalIgnoreCase))).Select(t => t.j).ToArray())];
        int[][] mentions = [.. roster.Entities.Select((e, a) => located[a].SelectMany(j => e.Forms.Where(f => f.Length > 1)
            .SelectMany(f => FormPlaces.Apart(sentences[j], f)).Select(i => positions.Position(j, i))).Distinct().Order().ToArray())];
        places = new(located, mentions);
        words = [.. sentences.Select(l => WordClasses.Of(l, roster.Entities).ToArray())];
    }

    /// <summary>Null when the answers are not one a question, or when the occurrence rows (occurrences × persons) would pass
    /// <paramref name="maxRows"/>, counted before any row is built.</summary>
    internal static List<EventOccurrence>? Of(EventRoster roster, SentencePositions positions, int maxRows = EvidenceBounds.MaxOccurrenceRows)
    {
        if (roster.Questions.Count != roster.Answers.Count) return null;
        if (roster.Entities.Count == 0) return [];
        var reading = new EventOccurrences(roster, positions);
        var asked = Enumerable.Range(0, roster.Questions.Count).ToLookup(i => roster.Questions[i].Sentence);
        var sentences = asked.Select(t => t.Key).Concat(roster.Sentences.Where(t => !asked.Contains(t)).Distinct())
            .Select(s => reading.Sentence(s, [.. asked[s]])).ToList();
        if ((long)sentences.Sum(s => s.Count) * roster.Entities.Count > maxRows) return null;
        return [.. sentences.SelectMany(s => s.Occurrences())];
    }

    private OccurrenceSentence Sentence(string s, int[] part)
    {
        var j = once.GetValueOrDefault(s, -1);
        return new(roster, positions, places, s, j, part, Words(s, j));
    }

    // The sentence's words with the sentence before and after, each across a boundary word.
    private Word[] Words(string s, int j)
    {
        var sentences = roster.Sentences;
        var stream = new List<Word>();
        if (j > 0) stream.AddRange([.. words[j - 1].Select(t => t with { At = t.At - sentences[j - 1].Length - 2 }), new(-1, WordClasses.Boundary, -1)]);
        stream.AddRange(j >= 0 ? words[j] : WordClasses.Of(s, roster.Entities));
        if (j >= 0 && j + 1 < sentences.Count) stream.AddRange([new(s.Length, WordClasses.Boundary, -1), .. words[j + 1].Select(t => t with { At = t.At + s.Length + 1 })]);
        return [.. stream.OrderBy(t => t.At)];
    }
}

internal sealed record EntityPlaces(int[][] Located, int[][] Mentions);

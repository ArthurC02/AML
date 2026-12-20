using Aml.Core.PublicTextReading.NewsModels.Asking.Questions;
using Aml.Core.PublicTextReading.NewsModels.EvidenceTerms;
using Aml.Core.PublicTextReading.NewsModels.Participants.Words;
using Aml.Core.PublicTextReading.ProcedureEvents;
using static Aml.Core.PublicTextReading.NewsModels.EvidenceTerms.FeatureScales;

namespace Aml.Core.PublicTextReading.NewsModels.Participants.Occurrences;

/// <summary>A trigger written in a sentence: its kind (the event type's name), start and end.</summary>
internal readonly record struct PlacedTrigger(string Kind, int At, int End);

/// <summary>What one sentence gives all its occurrences: words, questions, mentions, triggers, clauses, each person's answers
/// and the features of the person in the sentence (watchlist-and-adverse-information.md#paired-evidence-opt-in).</summary>
internal sealed class OccurrenceSentence
{
    internal const int Labels = EventLabels.WithoutLast;
    private const float Present = .001f;

    internal OccurrenceSentence(EventRoster roster, SentencePositions positions, EntityPlaces places, string s, int j, int[] part, Word[] words)
    {
        var located = places.Located;
        Roster = roster;
        Positions = positions;
        Mentions = places.Mentions;
        Text = s;
        Index = j;
        Part = part;
        Words = words;
        var n = roster.Entities.Count;
        Asks = [.. Enumerable.Range(0, n).Select(a => part.Where(i => roster.Questions[i].Entity == a).ToArray())];
        Starts = [.. roster.Entities.Select(e => e.Forms.Where(f => f.Length > 1).SelectMany(f => FormPlaces.Apart(s, f)).Distinct().Order().ToArray())];
        Triggers = [.. EventTriggers.Placed(s).Select(t => new PlacedTrigger(t.Type.ToString(), t.Match.Index, t.Match.Index + t.Match.Length))];
        Clause = Clauses(s);
        Probabilities = [.. Asks.Select(ii => EventLabels.All.Take(Labels).Select(h => ii.Select(u => roster.Answers[u].GetValueOrDefault(h)).DefaultIfEmpty().Max()).ToArray())];
        var named = Starts.Count(z => z.Length > 0);
        var group = EventQuestions.NamesGroup(s);
        Base = [.. Enumerable.Range(0, n).Select(a => BaseFeatures(a, located[a], named, group))];
    }

    internal EventRoster Roster { get; }
    internal SentencePositions Positions { get; }
    internal int[][] Mentions { get; }
    internal string Text { get; }
    internal int Index { get; }
    internal int[] Part { get; }
    internal Word[] Words { get; }
    internal int[][] Asks { get; }
    internal int[][] Starts { get; }
    internal PlacedTrigger[] Triggers { get; }
    internal int[] Clause { get; }
    internal float[][] Probabilities { get; }
    internal float[][] Base { get; }

    private static int[] Clauses(string s)
    {
        var clause = new int[s.Length + 1];
        for (var i = 0; i < s.Length; i++) clause[i + 1] = clause[i] + (ClauseMarks.Cuts.Contains(s[i]) ? 1 : 0);
        return clause;
    }

    internal IEnumerable<EventOccurrence> Occurrences() =>
        Enumerable.Range(0, Labels).SelectMany(k => Anchors(k).Select(anchor => Occurrence(k, anchor)));

    /// <summary>How many occurrences <see cref="Occurrences"/> gives, without building their rows.</summary>
    internal int Count => Enumerable.Range(0, Labels).Sum(k => Anchors(k).Count());

    // The label's triggers in order, one each; without one, the whole sentence when any person has an answer for the label.
    private IEnumerable<int> Anchors(int k)
    {
        var cues = Cues(k);
        return cues.Length == 0 && !Probabilities.Any(row => row[k] >= Present) ? [] : cues.Distinct().Order().DefaultIfEmpty(-1);
    }

    internal int[] Cues(int k)
    {
        var kind = new EventLabel(k).Kind;
        return [.. Triggers.Where(t => t.Kind == kind).Select(t => t.At)];
    }

    private EventOccurrence Occurrence(int k, int anchor)
    {
        var place = OccurrenceAnchor.Of(this, k, anchor);
        var rows = Enumerable.Range(0, Roster.Entities.Count).Select(a => OccurrenceRow.Of(this, place, k, a)).ToArray();
        return new(Index, k, Asks, rows, anchor, place.End);
    }

    private float[] BaseFeatures(int a, int[] located, int named, bool group)
    {
        var (s, j, e, ii) = (Text, Index, Roster.Entities[a], Asks[a]);
        var first = Starts[a].FirstOrDefault(-1);
        var prev = j < 0 ? -1 : located.Where(x => x < j).DefaultIfEmpty(-1).Max();
        var following = j < 0 ? -1 : located.FirstOrDefault(x => x > j, -1);
        var questions = Roster.Questions;
        return [Flag(ii.Length > 0), Flag(first >= 0), Flag(ii.Any(i => questions[i].Whole)), Flag(ii.Any(i => questions[i].CaseOnly)),
            Flag(e.Role == "PER-Suspect"), Flag(e.Role == "PER-Victim"), Flag(e.Role == "PER-Official"), Flag(TaggedEntity.IsOrganisation(e.Role)),
            Count(e.Mentions), Count(Starts[a].Length), Count(Roster.Entities.Count), Count(named), Flag(Roster.Release), Flag(group),
            Flag(prev >= 0), prev < 0 ? 0 : 1f / (j - prev), following < 0 ? 0 : 1f / (following - j), first < 0 ? 0 : first / (float)s.Length,
            Count(Triggers.Length), Count(s.Length / 8), Count(Probabilities[a].Count(z => z >= EventAnswers.EventThreshold)), Probabilities[a][EventLabels.PriorIndex]];
    }
}

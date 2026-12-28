using Aml.Core.PublicTextReading.NewsModels.Asking.Questions;
using Aml.Core.PublicTextReading.NewsModels.EvidenceTerms;
using Aml.Core.PublicTextReading.NewsModels.Participants.Words;
using Aml.Core.PublicTextReading.ProcedureEvents;
using static Aml.Core.PublicTextReading.NewsModels.EvidenceTerms.FeatureScales;

namespace Aml.Core.PublicTextReading.NewsModels.Participants.Occurrences;

internal readonly record struct PlacedTrigger(string Kind, int At, int End);

internal sealed class OccurrenceSentence
{
    internal const int Labels = EventLabels.WithoutLast;
    private const float Present = .001f;

    private readonly EventOccurrences document;
    private readonly int named;
    private readonly bool group;

    internal OccurrenceSentence(EventOccurrences document, string s, int[] part)
    {
        this.document = document;
        var roster = document.Roster;
        Text = s;
        Index = document.Index(s);
        Part = part;
        Words = document.Words(s);
        Asks = [.. Enumerable.Range(0, roster.Entities.Count).Select(a => part.Where(i => roster.Questions[i].Entity == a).ToArray())];
        Starts = [.. roster.Entities.Select(e => e.Forms.Where(f => f.Length > 1).SelectMany(f => FormPlaces.Apart(s, f)).Distinct().Order().ToArray())];
        Triggers = [.. EventTriggers.Placed(s).Select(t => new PlacedTrigger(t.Type.ToString(), t.Match.Index, t.Match.Index + t.Match.Length))];
        Clause = Clauses(s);
        Probabilities = [.. Asks.Select(ii => EventLabels.All.Take(Labels).Select(h => ii.Select(u => roster.Answers[u].GetValueOrDefault(h)).DefaultIfEmpty().Max()).ToArray())];
        named = Starts.Count(z => z.Length > 0);
        group = EventQuestions.NamesGroup(s);
        Base = [.. Enumerable.Range(0, roster.Entities.Count).Select(BaseFeatures)];
    }

    internal EventRoster Roster => document.Roster;
    internal SentencePositions Positions => document.Positions;
    internal int[][] Mentions => document.Mentions;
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

    internal int Count => Enumerable.Range(0, Labels).Sum(k => Anchors(k).Count());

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
        var rows = Enumerable.Range(0, Roster.Entities.Count).Select(a => OccurrenceRow.Of(this, place, a)).ToArray();
        return new(Index, k, Asks, rows, anchor, place.End);
    }

    private float[] BaseFeatures(int a)
    {
        var (s, j, e, ii, located) = (Text, Index, Roster.Entities[a], Asks[a], document.Located[a]);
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

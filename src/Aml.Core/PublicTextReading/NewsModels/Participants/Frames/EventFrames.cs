using System.Text.RegularExpressions;
using Aml.Core.PublicTextReading.NewsModels.Asking;
using Aml.Core.PublicTextReading.NewsModels.Asking.Questions;
using Aml.Core.PublicTextReading.NewsModels.EvidenceTerms;
using Aml.Core.PublicTextReading.NewsModels.Participants.Occurrences;
using Aml.Core.PublicTextReading.ProcedureEvents;
using static Aml.Core.PublicTextReading.NewsModels.EvidenceTerms.FeatureScales;

namespace Aml.Core.PublicTextReading.NewsModels.Participants.Frames;

/// <summary>Each triggered occurrence's frame: the clause round its trigger, who is named there, and the event model asked again
/// on that clause alone (watchlist-and-adverse-information.md#paired-evidence-opt-in).</summary>
internal static class EventFrames
{
    internal const int Width = 10, Inside = 1, Crossed = 4, Multiple = 5, Again = 9;
    internal const int MaxRereads = 12, MaxGap = 5;
    private const string ChainWords = "、及與和暨 /";
    private static readonly Regex Plural = new(@"共同|分別|一同|一併|均|各自|等人|二人|兩人|三人");

    private sealed record Plan(int Occurrence, int Person, string Name, string Span, string Kind, int SentenceIndex, int At, bool Shared, bool Cross, float Probability);

    private sealed record Named(int Person, string Form, int At);

    /// <summary>Per occurrence and person the frame values; null when the event model does not give one answer a question.</summary>
    internal static float[][][]? Read(EventRoster roster, IReadOnlyList<EventOccurrence> occurrences, INewsModel model, Func<string, string, bool> fits)
    {
        var frames = occurrences.Select(o => o.People.Select(_ => Unframed()).ToArray()).ToArray();
        var plans = new List<Plan>();
        var groups = occurrences.Select((o, i) => (o, i)).GroupBy(x => (x.o.SentenceIndex, x.o.Anchor, x.o.End)).Where(g => g.Key.SentenceIndex >= 0 && g.Key.Anchor >= 0);
        foreach (var g in groups) plans.AddRange(Frame(roster, [.. g], frames, fits));
        return Reread(roster, plans, frames, model) ? frames : null;
    }

    private static float[] Unframed()
    {
        var frame = new float[Width];
        frame[Again] = -1;
        return frame;
    }

    private static IEnumerable<Named> Names(EventRoster roster, string span) =>
        roster.Entities.Select((e, a) => (a, Form: e.Forms.Where(t => t.Length > 1 && span.Contains(t, StringComparison.OrdinalIgnoreCase))
                .OrderByDescending(t => t.Length).ThenBy(t => t, StringComparer.Ordinal).FirstOrDefault()))
            .Where(x => x.Form is not null).Select(x => new Named(x.a, x.Form!, span.LastIndexOf(x.Form!, StringComparison.OrdinalIgnoreCase)));

    private static FrameClause Widen(EventRoster roster, FrameClause clause) =>
        clause.Cross || Names(roster, clause.Span).Any() || clause.Depth >= FrameClause.MaxDepth || FrameClause.Stop.IsMatch(clause.Span) ? clause
            : clause.Extend() is { } wider ? Widen(roster, wider) : clause;

    private static List<Plan> Frame(EventRoster roster, List<(EventOccurrence o, int i)> group, float[][][] frames, Func<string, string, bool> fits)
    {
        var (j, at, end) = (group[0].o.SentenceIndex, group[0].o.Anchor, group[0].o.End);
        var line = roster.Sentences[j];
        var clause = Widen(roster, FrameClause.Around(roster.Sentences, j, at, end));
        var span = clause.Span;
        var mentions = Names(roster, span).ToArray();
        // A name inside a longer name of another person is not a second person.
        var people = mentions.Where(t => !mentions.Any(b => b.Person != t.Person && b.At <= t.At && b.At + b.Form.Length >= t.At + t.Form.Length)).OrderBy(t => t.At).ToArray();
        var chain = people.Length > 1 && people.Zip(people.Skip(1)).All(p => Chained(span, p.First, p.Second));
        var joint = people.Length > 1 && (chain || Plural.IsMatch(span) || EventQuestions.NamesGroup(span));
        var multi = EventTriggers.Placed(span).Count > 1;
        foreach (var (o, i) in group)
            frames[i] = [.. Enumerable.Range(0, o.People.Length).Select(a => Features(Array.FindIndex(people, p => p.Person == a), people.Length, joint, clause, multi))];
        return [.. group.SelectMany(x => Enumerable.Range(0, x.o.People.Length).Select(a => (x, a, index: Array.FindIndex(people, p => p.Person == a))))
            .Where(y => y.index >= 0 && span != line && fits(people[y.index].Form, span))
            .Select(y => new Plan(y.x.i, y.a, people[y.index].Form, span, EventLabels.All[y.x.o.Label], j, at, joint, clause.Cross, y.x.o.People[y.a].Features[OccurrenceRow.Probability]))];
    }

    private static bool Chained(string span, Named first, Named second)
    {
        int start = first.At + first.Form.Length, stop = second.At;
        return stop > start && stop - start <= MaxGap && span[start..stop].All(ch => ChainWords.Contains(ch));
    }

    private static float[] Features(int index, int people, bool joint, FrameClause clause, bool multi) =>
        [1, Flag(index >= 0), Flag(joint && index >= 0), Flag(people == 1 && index >= 0), Flag(clause.Cross), Flag(multi), Count(people), clause.Depth / 2f,
            Flag(index >= 0 && index == people - 1), -1];

    // The clauses the most persons share first, then across sentences, then the weaker answers; at most MaxRereads, and only what the
    // reading's classification limit leaves.
    private static bool Reread(EventRoster roster, List<Plan> plans, float[][][] frames, INewsModel model)
    {
        var todo = plans.OrderByDescending(p => p.Shared).ThenByDescending(p => p.Cross).ThenBy(p => p.Probability >= EventAnswers.EventThresholdAsFloat)
            .ThenBy(p => p.SentenceIndex).ThenBy(p => p.At).ThenBy(p => p.Name, StringComparer.Ordinal)
            .Select(p => (p.Name, p.Span)).Distinct().Take(Math.Min(MaxRereads, Math.Max(0, EventQuestions.MaxClassifications - roster.Questions.Count))).ToArray();
        if (todo.Length == 0) return true;
        var votes = model.Events(roster.Text, todo);
        if (votes.Count != todo.Length) return false;
        var answers = todo.Zip(votes).ToDictionary(t => t.First, t => t.Second);
        foreach (var p in plans.Where(p => answers.ContainsKey((p.Name, p.Span))))
            frames[p.Occurrence][p.Person][Again] = EventAnswers.Contrary(answers[(p.Name, p.Span)], p.Kind) ? 0 : answers[(p.Name, p.Span)].GetValueOrDefault(p.Kind);
        return true;
    }
}

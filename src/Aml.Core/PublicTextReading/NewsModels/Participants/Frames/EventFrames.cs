using Aml.Core.PublicTextReading.NewsModels.Asking;
using Aml.Core.PublicTextReading.NewsModels.Asking.Questions;
using Aml.Core.PublicTextReading.NewsModels.EvidenceTerms;
using Aml.Core.PublicTextReading.NewsModels.Participants.Occurrences;

namespace Aml.Core.PublicTextReading.NewsModels.Participants.Frames;

internal static class EventFrames
{
    internal const int Width = 10, Inside = 1, Crossed = 4, Multiple = 5, Again = 9;
    internal const int MaxRereads = 12;

    private sealed record Plan(int Occurrence, int Person, string Name, string Span, string Kind, int SentenceIndex, int At, bool Shared, bool Cross, float Probability);

    internal static float[][][]? Read(EventRoster roster, IReadOnlyList<EventOccurrence> occurrences, INewsModel model)
    {
        var frames = occurrences.Select(o => o.People.Select(_ => Unframed()).ToArray()).ToArray();
        var framed = occurrences.Select((o, i) => (o, i)).Where(x => x.o.SentenceIndex >= 0 && x.o.Anchor >= 0).GroupBy(x => (x.o.SentenceIndex, x.o.Anchor, x.o.End))
            .Select(g => (Clause: ClausePeople.Of(roster, g.First().o), Occurrences: g)).SelectMany(c => c.Occurrences.Select(x => (c.Clause, x.o, x.i))).ToList();
        foreach (var (clause, o, i) in framed) frames[i] = [.. Enumerable.Range(0, o.People.Length).Select(clause.Features)];
        var plans = framed.SelectMany(x => Plans(x.Clause, x.o, x.i)).Where(p => model.EventInputFits!(p.Name, p.Span)).ToList();
        if (Reread(roster, plans, model) is not { } answers) return null;
        foreach (var p in plans.Where(p => answers.ContainsKey((p.Name, p.Span))))
            frames[p.Occurrence][p.Person][Again] = EventAnswers.Contrary(answers[(p.Name, p.Span)], p.Kind) ? 0 : answers[(p.Name, p.Span)].GetValueOrDefault(p.Kind);
        return frames;
    }

    private static float[] Unframed()
    {
        var frame = new float[Width];
        frame[Again] = -1;
        return frame;
    }

    private static IEnumerable<Plan> Plans(ClausePeople clause, EventOccurrence o, int i)
    {
        var (span, cross) = (clause.Clause.Span, clause.Clause.Cross);
        if (clause.Clause.WholeSentence) return [];
        return Enumerable.Range(0, o.People.Length).Select(a => (a, index: clause.Place(a))).Where(y => y.index >= 0)
            .Select(y => new Plan(i, y.a, clause.People[y.index].Form, span, EventLabels.All[o.Label], o.SentenceIndex, o.Anchor, clause.Joint, cross,
                o.People[y.a].Features[OccurrenceRow.Probability]));
    }

    private static Dictionary<(string Name, string Span), IReadOnlyDictionary<string, float>>? Reread(EventRoster roster, List<Plan> plans, INewsModel model)
    {
        var todo = plans.OrderByDescending(p => p.Shared).ThenByDescending(p => p.Cross).ThenBy(p => p.Probability >= EventAnswers.EventThresholdAsFloat)
            .ThenBy(p => p.SentenceIndex).ThenBy(p => p.At).ThenBy(p => p.Name, StringComparer.Ordinal)
            .Select(p => (p.Name, p.Span)).Distinct().Take(Math.Min(MaxRereads, Math.Max(0, EventQuestions.MaxClassifications - roster.Questions.Count))).ToArray();
        if (todo.Length == 0) return [];
        var votes = model.Events(roster.Text, todo);
        return votes.Count != todo.Length ? null : todo.Zip(votes).ToDictionary(t => t.First, t => t.Second);
    }
}

using System.Text.RegularExpressions;
using Aml.Core.PublicTextReading.NewsModels.Asking.Questions;
using Aml.Core.PublicTextReading.NewsModels.Participants.Occurrences;
using Aml.Core.PublicTextReading.ProcedureEvents;
using static Aml.Core.PublicTextReading.NewsModels.EvidenceTerms.FeatureScales;

namespace Aml.Core.PublicTextReading.NewsModels.Participants.Frames;

internal sealed record NamedPerson(int Person, string Form, int At);

internal sealed record ClausePeople(FrameClause Clause, NamedPerson[] People, bool Joint, bool Multiple)
{
    internal const int MaxGap = 5;
    private const string ChainWords = "、及與和暨 /";
    private static readonly Regex Plural = new(@"共同|分別|一同|一併|均|各自|等人|二人|兩人|三人");

    internal static ClausePeople Of(EventRoster roster, EventOccurrence occurrence)
    {
        var clause = Widen(roster, FrameClause.Around(roster.Sentences, occurrence));
        var span = clause.Span;
        var mentions = Names(roster, span).ToArray();
        var people = mentions.Where(t => !mentions.Any(b => b.Person != t.Person && b.At <= t.At && b.At + b.Form.Length >= t.At + t.Form.Length)).OrderBy(t => t.At).ToArray();
        var chain = people.Length > 1 && people.Zip(people.Skip(1)).All(p => Chained(span, p.First, p.Second));
        var joint = people.Length > 1 && (chain || Plural.IsMatch(span) || EventQuestions.NamesGroup(span));
        return new(clause, people, joint, EventTriggers.Placed(span).Count > 1);
    }

    internal int Place(int person) => Array.FindIndex(People, p => p.Person == person);

    internal float[] Features(int person)
    {
        var (index, people) = (Place(person), People.Length);
        return [1, Flag(index >= 0), Flag(Joint && index >= 0), Flag(people == 1 && index >= 0), Flag(Clause.Cross), Flag(Multiple), Count(people), Clause.Depth / 2f,
            Flag(index >= 0 && index == people - 1), -1];
    }

    private static IEnumerable<NamedPerson> Names(EventRoster roster, string span) =>
        roster.Entities.Select((e, a) => (a, Form: e.Forms.Where(t => t.Length > 1 && span.Contains(t, StringComparison.OrdinalIgnoreCase))
                .OrderByDescending(t => t.Length).ThenBy(t => t, StringComparer.Ordinal).FirstOrDefault()))
            .Where(x => x.Form is not null).Select(x => new NamedPerson(x.a, x.Form!, span.LastIndexOf(x.Form!, StringComparison.OrdinalIgnoreCase)));

    private static FrameClause Widen(EventRoster roster, FrameClause clause)
    {
        if (clause.Cross || Names(roster, clause.Span).Any() || clause.Depth >= FrameClause.MaxDepth || FrameClause.Stop.IsMatch(clause.Span)) return clause;
        return clause.Extend() is { } wider ? Widen(roster, wider) : clause;
    }

    private static bool Chained(string span, NamedPerson first, NamedPerson second)
    {
        int start = first.At + first.Form.Length, stop = second.At;
        return stop > start && stop - start <= MaxGap && span[start..stop].All(ch => ChainWords.Contains(ch));
    }
}

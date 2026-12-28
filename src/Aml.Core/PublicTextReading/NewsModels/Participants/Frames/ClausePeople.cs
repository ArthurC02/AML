using System.Text.RegularExpressions;
using Aml.Core.PublicTextReading.NewsModels.Asking.Questions;
using Aml.Core.PublicTextReading.NewsModels.Participants.Words;
using Aml.Core.PublicTextReading.ProcedureEvents;
using static Aml.Core.PublicTextReading.NewsModels.EvidenceTerms.FeatureScales;

namespace Aml.Core.PublicTextReading.NewsModels.Participants.Frames;

internal sealed record ClausePeople(FrameClause Clause, PersonSpan[] People, bool Joint, bool Multiple)
{
    internal const int MaxGap = 5;
    private const string ChainWords = "、及與和暨 /";
    private static readonly Regex Plural = new(@"共同|分別|一同|一併|均|各自|等人|二人|兩人|三人");

    internal static ClausePeople Of(EventRoster roster, FrameClause around)
    {
        var clause = Widen(roster, around);
        var span = clause.Span;
        var mentions = Names(roster, span).ToArray();
        var people = mentions.Where(t => !mentions.Any(b => b.Person != t.Person && b.Start <= t.Start && b.End >= t.End)).OrderBy(t => t.Start).ToArray();
        var chain = people.Zip(people.Skip(1), (a, b) => (From: a.End, To: b.Start))
            .All(gap => gap.To > gap.From && gap.To - gap.From <= MaxGap && span[gap.From..gap.To].All(ch => ChainWords.Contains(ch)));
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

    private static IEnumerable<PersonSpan> Names(EventRoster roster, string span) =>
        roster.Entities.Select((e, a) => (a, Form: e.Forms.Where(t => t.Length > 1 && span.Contains(t, StringComparison.OrdinalIgnoreCase))
                .OrderByDescending(t => t.Length).ThenBy(t => t, StringComparer.Ordinal).FirstOrDefault()))
            .Where(x => x.Form is not null).Select(x => new PersonSpan(x.a, x.Form!, span.LastIndexOf(x.Form!, StringComparison.OrdinalIgnoreCase)));

    private static FrameClause Widen(EventRoster roster, FrameClause clause)
    {
        if (clause.Cross || Names(roster, clause.Span).Any() || clause.Depth >= FrameClause.MaxDepth || FrameClause.Stop.IsMatch(clause.Span)) return clause;
        return clause.Extend() is { } wider ? Widen(roster, wider) : clause;
    }
}

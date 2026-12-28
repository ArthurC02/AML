using Aml.Core.PublicTextReading.NamedPersons;

namespace Aml.Core.PublicTextReading.ProcedureEvents;

internal sealed class EventActors(List<Mention> mentions)
{
    private readonly List<Mention> _notBystanders = mentions.FindAll(m => !m.IsBystander);

    private readonly Dictionary<string, string> _shownAs = mentions.GroupBy(m => m.Key, StringComparer.Ordinal)
        .ToDictionary(g => g.Key, g => (g.FirstOrDefault(m => !m.Anonymous) ?? g.First()).Name, StringComparer.Ordinal);

    public Mention? Of(NewsClause clause, int trigger) => Of(_notBystanders, clause, trigger) ?? Of(mentions, clause, trigger);

    public string ShownAs(Mention actor) => _shownAs[actor.Key];

    private static Mention? Of(List<Mention> counted, NewsClause clause, int trigger)
    {
        var first = FirstAtOrAfter(counted, clause.Start);
        var next = FirstAtOrAfter(counted, trigger);
        if (next > first) return counted[next - 1];
        if (next < counted.Count && counted[next].At < clause.End) return counted[next];
        var earlier = first > 0 ? counted[first - 1] : null;
        return earlier?.At >= clause.Sentence.Start || clause.HasPronoun ? earlier : null;
    }

    private static int FirstAtOrAfter(List<Mention> mentions, int at)
    {
        int lo = 0, hi = mentions.Count;
        while (lo < hi)
        {
            var mid = (lo + hi) / 2;
            (lo, hi) = mentions[mid].At < at ? (mid + 1, hi) : (lo, mid);
        }
        return lo;
    }
}

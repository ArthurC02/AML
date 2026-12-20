using System.Text.RegularExpressions;
using Aml.Core.PublicTextReading.NamedPersons;

namespace Aml.Core.PublicTextReading.ProcedureEvents;

/// <summary>Who an event is about: the mention nearest its keyword (watchlist-and-adverse-information.md#news-digest).</summary>
internal static partial class EventActor
{
    // An official, witness or victim (檢察官陳志強起訴王明) is the actor only when nobody else is.
    public static Mention? Of(List<Mention> mentions, int sentence, int clause, int clauseLength, int trigger, bool pronoun) =>
        Of(mentions, sentence, clause, clauseLength, trigger, pronoun, skipBystanders: true)
        ?? Of(mentions, sentence, clause, clauseLength, trigger, pronoun, skipBystanders: false);

    private static Mention? Of(List<Mention> mentions, int sentence, int clause, int clauseLength, int trigger, bool pronoun, bool skipBystanders)
    {
        // The last counted mention of the clause before the trigger, else the first at or after it.
        var first = FirstAtOrAfter(mentions, clause);
        var end = clause + clauseLength;
        var at = NextCounted(mentions, first, end, skipBystanders);
        Mention? before = null;
        while (at >= 0 && mentions[at].At < trigger)
        {
            before = mentions[at];
            at = NextCounted(mentions, at + 1, end, skipBystanders);
        }
        if ((before ?? (at >= 0 ? mentions[at] : null)) is { } inClause) return inClause;
        var earlier = PreviousCounted(mentions, first - 1, skipBystanders) is var k and >= 0 ? mentions[k] : null;
        return pronoun ? earlier : earlier is { } e && e.At >= sentence ? e : null;
    }

    private static bool Counts(Mention m, bool skipBystanders) => !(skipBystanders && m.Role is { } role && Bystanders.Contains(role.TrimStart(NewsRoles.FormerMark)));

    // The index of the first counted mention from i that starts before end, or -1.
    private static int NextCounted(List<Mention> mentions, int i, int end, bool skipBystanders)
    {
        while (i < mentions.Count && mentions[i].At < end && !Counts(mentions[i], skipBystanders)) i++;
        return i < mentions.Count && mentions[i].At < end ? i : -1;
    }

    private static int PreviousCounted(List<Mention> mentions, int i, bool skipBystanders)
    {
        while (i >= 0 && !Counts(mentions[i], skipBystanders)) i--;
        return i;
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

    private static readonly HashSet<string> Bystanders = new(["主任檢察官", "檢察官", "審判長", "法官", "律師", "辯護人", "警員", "員警", "警官", "證人", "告訴人", "被害人"], StringComparer.Ordinal);

    [GeneratedRegex("(?<!其)他(?![們人])|她(?!們)|該男|該女|渠(?!道)|(?<![尤極])其(?![他中餘實後次])")]
    internal static partial Regex Pronoun();
}

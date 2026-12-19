using System.Text.RegularExpressions;
using static Aml.Core.PublicTextReading.Ages.StatedAgeWording;

namespace Aml.Core.PublicTextReading.Ages;

/// <summary>The age expressions no closed form read: the item is then not read completely, and one within reach of a mention
/// gives an uncertain age of each number of its numbers' chains (extraction-and-normalization.md#ages-in-source-text).</summary>
internal static class UnreadAges
{
    private const int CjkReach = 12, EnglishReach = 24, WalkReach = 16, VagueWidening = 9;
    private const string Walked = RangeCharacters + ChoiceCharacters + ListMark + DecimalPoints + FullYearMarks + VagueWords;

    /// <summary>Null when no searched form is named or no marker is left unread; each chain is given once.</summary>
    internal static List<StatedAge>? Read(string sentence, NumberChains chains, MatchCollection markers, bool[] read)
    {
        var unread = markers.Where(m => !read[m.Index]).ToList();
        if (unread.Count == 0 || chains.MentionStarts.Count == 0) return null;
        var (cover, found, given) = (sentence.Length, new List<StatedAge>(), new HashSet<int>());
        for (var i = unread.Count - 1; i >= 0; i--) Collect(sentence, chains, unread[i], ref cover, found, given);
        return found;
    }

    // A unit inside the expression of a later one (the first 歲 of 30歲至40歲) is part of it: right to left, so linear. The
    // walk stops at a mention's end or a year (李四60歲, 22-2024-60歲 are 60); the reach is measured from the chain's nearest number.
    private static void Collect(string sentence, NumberChains chains, Match m, ref int cover, List<StatedAge> found, HashSet<int> given)
    {
        var cjk = AgeUnits.Contains(m.Value, StringComparison.Ordinal);
        if (cjk && m.Index >= cover) return;
        var (lastEnd, nextStart) = (EndBefore(chains.MentionEnds, m.Index), StartAfter(chains.MentionStarts, m.Index + m.Length));
        var from = cjk ? WalkStart(sentence, chains, m.Index, Math.Max(lastEnd, 0)) : m.Index;
        if (cjk) cover = from;
        var members = cjk ? Chinese(sentence, chains, from, m.Index, given) : English(sentence, chains, m, lastEnd, nextStart, given);
        var start = members.Count == 0 ? from : Math.Min(from, chains[members[0]].Index);
        var end = members.Count == 0 ? m.Index + m.Length : Math.Max(m.Index + m.Length, chains[members[^1]].End);
        var reach = cjk ? CjkReach : EnglishReach;
        if (!(lastEnd >= 0 && start - lastEnd < reach || nextStart >= 0 && nextStart - end < reach)) return;
        given.UnionWith(members.Select(chains.ChainStart));
        found.AddRange(char.IsAsciiDigit(m.Value[0]) ? [Uncertain((m.Value[0] - '0') * 10, (m.Value[0] - '0') * 10 + VagueWidening)] : Ages(sentence, chains, members));
    }

    private static int WalkStart(string sentence, NumberChains chains, int unit, int floor)
    {
        var from = unit;
        while (from > floor && unit - from < WalkReach && IsWalked(sentence, from - 1) && !chains.IsYearAt(from - 1)) from--;
        return chains.StartOf(from);
    }

    private static int EndBefore(List<int> ends, int at)
    {
        var i = ends.BinarySearch(at);
        i = i < 0 ? ~i - 1 : i;
        return i >= 0 ? ends[i] : -1;
    }

    private static int StartAfter(List<int> starts, int at)
    {
        var i = starts.BinarySearch(at);
        i = i < 0 ? ~i : i;
        return i < starts.Count ? starts[i] : -1;
    }

    // The expression's own numbers and every number chained to them (30至40歲 is 30 and 40). An age at the event (45歲時,
    // 時年45歲) drops only its own number.
    private static List<int> Chinese(string sentence, NumberChains chains, int from, int unit, HashSet<int> given)
    {
        var own = chains.Within(from, unit);
        var members = own.Select(chains.ChainStart).Distinct().Where(s => !given.Contains(s)).SelectMany(chains.Chain).ToList();
        if (own.Count > 0 && sentence.AsSpan(unit + 1).StartsWith(EventAfterUnit, StringComparison.Ordinal)) members.Remove(own[^1]);
        members.RemoveAll(p => sentence.AsSpan(0, chains[p].Index).TrimEnd().EndsWith(EventBeforeNumber, StringComparison.Ordinal));
        return members;
    }

    // Every number on the marker's side (after age, aged; before the others) within the reach and short of a mention, years and
    // durations aside, and their chains whole (age (2024) 60 is 60). N0s: N0 to N0+9; months, weeks, days, a duration nearest: none.
    private static List<int> English(string sentence, NumberChains chains, Match m, int lastEnd, int nextStart, HashSet<int> given)
    {
        var word = m.Value.ToLowerInvariant();
        if (char.IsAsciiDigit(word[0]) || ShortUnits.Any(u => word.StartsWith(u, StringComparison.Ordinal))) return [];
        var end = m.Index + m.Length;
        var after = word.StartsWith(Age, StringComparison.Ordinal);
        var window = after
            ? chains.Within(end, Math.Min(end + EnglishReach, nextStart >= 0 ? nextStart : sentence.Length))
            : chains.Within(Math.Max(m.Index - EnglishReach, Math.Max(lastEnd, 0)), m.Index);
        var nearest = window.Where(p => chains[p].Kind != NumberKind.Year).Select(p => chains[p].Kind).ToList();
        if (nearest.Count > 0 && (after ? nearest[0] : nearest[^1]) == NumberKind.Duration) return [];
        return [.. window.Where(p => chains[p].Kind == NumberKind.Number).Select(chains.ChainStart).Distinct().Where(s => !given.Contains(s)).SelectMany(chains.Chain)];
    }

    private static List<StatedAge> Ages(string sentence, NumberChains chains, List<int> members) =>
        [.. members.Select(p => chains[p]).Where(t => t.Age is not null).Select(t => Uncertain(t.Age!.Value, Vague(sentence, t.End) ? t.Age.Value + VagueWidening : t.Age.Value))];

    // The widened span never passes the oldest age (identity-rules.md#age-stated-in-a-source).
    private static StatedAge Uncertain(int low, int high) => new(low, StatedAtEventTime: false, Uncertain: true, Math.Min(high, StatedAgeValue.MaxAge));

    private static bool Vague(string sentence, int at) => at < sentence.Length
        && (VagueWords.Contains(sentence[at], StringComparison.Ordinal)
            || at + 1 < sentence.Length && Plus.Contains(sentence[at], StringComparison.Ordinal) && AgeUnits.Contains(sentence[at + 1], StringComparison.Ordinal));

    // Another unit is crossed only when a range or choice mark follows it (30歲至40歲), not a list's 、 (44歲、25歲).
    private static bool IsWalked(string sentence, int at) => sentence[at] is var c && (char.IsAsciiDigit(c) || CjkNumerals.Contains(c, StringComparison.Ordinal)
        || char.IsWhiteSpace(c) || Walked.Contains(c, StringComparison.Ordinal)
        || AgeUnits.Contains(c, StringComparison.Ordinal) && (RangeCharacters + ChoiceCharacters).Contains(sentence[at + 1], StringComparison.Ordinal));
}

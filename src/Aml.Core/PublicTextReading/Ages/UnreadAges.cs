using System.Text.RegularExpressions;
using static Aml.Core.PublicTextReading.Ages.StatedAgeWording;

namespace Aml.Core.PublicTextReading.Ages;

internal sealed class UnreadAges
{
    private const int CjkReach = 12, EnglishReach = 24, WalkReach = 16, VagueWidening = 9;
    private const string Walked = RangeCharacters + ChoiceCharacters + ListMark + DecimalPoints + FullYearMarks + VagueWords;

    private readonly NumberChains _chains;
    private readonly string _sentence;
    private readonly List<StatedAge> _found = [];
    private readonly HashSet<int> _given = [];
    private int _cover;

    private UnreadAges(NumberChains chains) => (_chains, _sentence, _cover) = (chains, chains.Sentence, chains.Sentence.Length);

    internal static List<StatedAge>? Read(NumberChains chains, List<Match> unread)
    {
        if (unread.Count == 0 || chains.MentionStarts.Count == 0) return null;
        var ages = new UnreadAges(chains);
        for (var i = unread.Count - 1; i >= 0; i--) ages.Collect(unread[i]);
        return ages._found;
    }

    private void Collect(Match m)
    {
        var cjk = AgeUnits.Contains(m.Value, StringComparison.Ordinal);
        if (cjk && m.Index >= _cover) return;
        var (lastEnd, nextStart) = (EndBefore(_chains.MentionEnds, m.Index), StartAfter(_chains.MentionStarts, m.Index + m.Length));
        var from = cjk ? WalkStart(m.Index, Math.Max(lastEnd, 0)) : m.Index;
        if (cjk) _cover = from;
        var members = cjk ? Chinese(from, m.Index) : English(m, lastEnd, nextStart);
        var start = members.Count == 0 ? from : Math.Min(from, _chains[members[0]].Index);
        var end = members.Count == 0 ? m.Index + m.Length : Math.Max(m.Index + m.Length, _chains[members[^1]].End);
        var reach = cjk ? CjkReach : EnglishReach;
        if (!(lastEnd >= 0 && start - lastEnd < reach || nextStart >= 0 && nextStart - end < reach)) return;
        _given.UnionWith(members.Select(_chains.ChainStart));
        _found.AddRange(char.IsAsciiDigit(m.Value[0]) ? [Uncertain((m.Value[0] - '0') * 10, (m.Value[0] - '0') * 10 + VagueWidening)] : Ages(members));
    }

    private int WalkStart(int unit, int floor)
    {
        var from = unit;
        while (from > floor && unit - from < WalkReach && IsWalked(_sentence, from - 1) && !_chains.IsYearAt(from - 1)) from--;
        return _chains.StartOf(from);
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

    private List<int> Chinese(int from, int unit)
    {
        var own = _chains.Within(from, unit);
        var members = NotGiven(own);
        if (own.Count > 0 && _sentence.AsSpan(unit + 1).StartsWith(EventAfterUnit, StringComparison.Ordinal)) members.Remove(own[^1]);
        members.RemoveAll(p => _sentence.AsSpan(0, _chains[p].Index).TrimEnd().EndsWith(EventBeforeNumber, StringComparison.Ordinal));
        return members;
    }

    private List<int> NotGiven(IEnumerable<int> positions) =>
        [.. positions.Select(_chains.ChainStart).Distinct().Where(s => !_given.Contains(s)).SelectMany(_chains.Chain)];

    private List<int> English(Match m, int lastEnd, int nextStart)
    {
        var word = m.Value.ToLowerInvariant();
        if (char.IsAsciiDigit(word[0]) || ShortUnits.Any(u => word.StartsWith(u, StringComparison.Ordinal))) return [];
        var end = m.Index + m.Length;
        var after = word.StartsWith(Age, StringComparison.Ordinal);
        var nextNameOrEnd = nextStart >= 0 ? nextStart : _sentence.Length;
        var window = after
            ? _chains.Within(end, Math.Min(end + EnglishReach, nextNameOrEnd))
            : _chains.Within(Math.Max(m.Index - EnglishReach, Math.Max(lastEnd, 0)), m.Index);
        var nearest = window.Where(p => _chains[p].Kind != NumberKind.Year).Select(p => _chains[p].Kind).ToList();
        if (nearest.Count > 0 && (after ? nearest[0] : nearest[^1]) == NumberKind.Duration) return [];
        return NotGiven(window.Where(p => _chains[p].Kind == NumberKind.Number));
    }

    private List<StatedAge> Ages(List<int> members) =>
        [.. members.Select(p => _chains[p]).Where(t => t.Age is not null).Select(t => Uncertain(t.Age!.Value, Vague(_sentence, t.End) ? t.Age.Value + VagueWidening : t.Age.Value))];

    private static StatedAge Uncertain(int low, int high) => new(low, StatedAtEventTime: false, Uncertain: true, Math.Min(high, StatedAgeValue.MaxAge));

    private static bool Vague(string sentence, int at) => at < sentence.Length
        && (VagueWords.Contains(sentence[at], StringComparison.Ordinal)
            || at + 1 < sentence.Length && Plus.Contains(sentence[at], StringComparison.Ordinal) && AgeUnits.Contains(sentence[at + 1], StringComparison.Ordinal));

    private static bool IsWalked(string sentence, int at) => sentence[at] is var c && (char.IsAsciiDigit(c) || CjkNumerals.Contains(c, StringComparison.Ordinal)
        || char.IsWhiteSpace(c) || Walked.Contains(c, StringComparison.Ordinal)
        || AgeUnits.Contains(c, StringComparison.Ordinal) && (RangeCharacters + ChoiceCharacters).Contains(sentence[at + 1], StringComparison.Ordinal));
}

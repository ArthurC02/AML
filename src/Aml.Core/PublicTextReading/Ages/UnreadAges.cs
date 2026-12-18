using System.Text.RegularExpressions;
using Aml.Core.PublicTextReading.NamedPersons;
using Aml.Core.SharedKernel;
using Aml.Core.SharedKernel.Normalization;

namespace Aml.Core.PublicTextReading.Ages;

/// <summary>
/// The age expressions of a sentence naming a Profile person that no closed form read: the item is then not read
/// completely, and one within reach of a mention is an uncertain age spanning the numbers it holds
/// (extraction-and-normalization.md#ages-in-source-text).
/// </summary>
internal static partial class UnreadAges
{
    private const int CjkReach = 12, EnglishReach = 24, WalkReach = 16, Indefinite = 9;
    private const string Walked = StatedAgeForms.RangeCharacters + StatedAgeForms.ChoiceCharacters + "、.．／足周週" + Vague;
    private const string Vague = "多餘余幾數";

    [GeneratedRegex("(?<!\\d)[0-9]{1,3}(?!\\d)")]
    private static partial Regex EnglishNumber();

    // Maximal runs of ASCII digits or of Chinese numerals.
    [GeneratedRegex($"[0-9]+|[{StatedAgeForms.CjkNumerals}]+")]
    private static partial Regex NumberRun();

    /// <summary>
    /// <paramref name="read"/>: the characters every closed form read. Adds an interval for each unread expression next to
    /// a mention; true when the sentence holds any unread one.
    /// </summary>
    internal static bool Read(string sentence, IReadOnlyList<string> names, bool[] read, List<(int Low, int High)> intervals)
    {
        var unread = StatedAgeForms.AgeMarkers().Matches(sentence).Where(m => !read[m.Index]).ToList();
        if (unread.Count == 0) return false;
        var mentions = names.Where(n => n.Length > 0).SelectMany(n => Mentions(sentence, n)).ToList();
        var (starts, ends) = (mentions.Select(m => m.Start).Order().ToList(), mentions.Select(m => m.End).Order().ToList());
        var cover = sentence.Length;
        for (var i = unread.Count - 1; i >= 0; i--) Collect(sentence, unread[i], starts, ends, ref cover, intervals);
        return true;
    }

    // A unit inside the expression of a later one (the first 歲 of 30歲至40歲) is part of it. Right to left, so linear.
    private static void Collect(string sentence, Match m, List<int> starts, List<int> ends, ref int cover, List<(int Low, int High)> intervals)
    {
        var cjk = m.Value is "歲" or "岁";
        if (cjk && m.Index >= cover) return;
        var from = cjk ? WalkStart(sentence, m.Index) : m.Index;
        if (cjk) cover = from;
        if (!Near(from, m.Index + m.Length, cjk ? CjkReach : EnglishReach, starts, ends)) return;
        if ((cjk ? Chinese(sentence, from, m.Index) : English(sentence, m)) is { } span) intervals.Add(span);
    }

    private static int WalkStart(string sentence, int unit)
    {
        var from = unit;
        while (from > 0 && unit - from < WalkReach && IsWalked(sentence, from - 1)) from--;
        return from;
    }

    // The gap between the expression and the nearest mention on either side, under the reach; by binary search.
    private static bool Near(int from, int to, int reach, List<int> starts, List<int> ends)
    {
        var before = ends.BinarySearch(from + 1);
        before = (before < 0 ? ~before : before) - 1;
        var after = starts.BinarySearch(to);
        after = after < 0 ? ~after : after;
        return before >= 0 && from - ends[before] < reach || after < starts.Count && starts[after] - to < reach;
    }

    private static (int, int)? Chinese(string sentence, int from, int unit)
    {
        if (unit + 1 < sentence.Length && sentence[unit + 1] == '時') return null; // 45歲時: at the event
        var runs = new List<Match>();
        for (var r = NumberRun().Match(sentence, from, unit - from); r.Success; r = r.NextMatch()) runs.Add(r);
        var numbers = runs.Select(r => Number(sentence, r.Index, r.Index + r.Length)).OfType<int>().ToList();
        if (numbers.Count == 0 || sentence.AsSpan(0, runs[0].Index).TrimEnd().EndsWith("時年", StringComparison.Ordinal)) return null;
        var vague = sentence.AsSpan(from, unit - from).ContainsAny(Vague);
        return (numbers.Min(), numbers.Max() + (vague ? Indefinite : 0));
    }

    private static int? Number(string sentence, int start, int end) =>
        char.IsAsciiDigit(sentence[start]) && TextCharacters.TouchesDecimalDigit(sentence, start, end - start) ? null
            : StatedAgeValue.Plausible(ChineseNumerals.Parse(sentence[start..end]));

    // aged N: the numbers after it; N years old, N-year-old, N y/o: before it; N0s: N0 to N0+9; months, weeks, days: none.
    private static (int, int)? English(string sentence, Match m)
    {
        var word = m.Value.ToLowerInvariant();
        if (char.IsAsciiDigit(word[0])) return ((word[0] - '0') * 10, (word[0] - '0') * 10 + Indefinite);
        if (word.StartsWith("month", StringComparison.Ordinal) || word.StartsWith("week", StringComparison.Ordinal) || word.StartsWith("day", StringComparison.Ordinal)) return null;
        var (from, to) = word.StartsWith("age", StringComparison.Ordinal) ? (m.Index + m.Length, m.Index + m.Length + EnglishReach) : (m.Index - EnglishReach, m.Index);
        var numbers = new List<int>();
        for (var n = EnglishNumber().Match(sentence, Math.Max(0, from)); n.Success && n.Index < to; n = n.NextMatch())
            numbers.AddRange(StatedAgeValue.Plausible(int.Parse(n.Value, System.Globalization.CultureInfo.InvariantCulture)) is { } age ? [age] : []);
        return numbers.Count == 0 ? null : (numbers.Min(), numbers.Max());
    }

    // Another unit is crossed only when a range or choice mark follows it (30歲至40歲), not a list's 、 (44歲、25歲).
    private static bool IsWalked(string sentence, int at) => sentence[at] is var c && (char.IsAsciiDigit(c) || StatedAgeForms.CjkNumerals.Contains(c, StringComparison.Ordinal)
        || char.IsWhiteSpace(c) || Walked.Contains(c, StringComparison.Ordinal)
        || c is '歲' or '岁' && (StatedAgeForms.RangeCharacters + StatedAgeForms.ChoiceCharacters).Contains(sentence[at + 1], StringComparison.Ordinal));

    private static IEnumerable<(int Start, int End)> Mentions(string sentence, string name)
    {
        var how = name.All(SearchedNameForms.HasNoCaseEquivalent) ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase;
        for (var at = sentence.IndexOf(name, how); at >= 0; at = sentence.IndexOf(name, at + name.Length, how)) yield return (at, at + name.Length);
    }
}

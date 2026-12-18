using System.Text.RegularExpressions;
using Aml.Core.PublicTextReading.NamedPersons;
using Aml.Core.SharedKernel;
using Aml.Core.SharedKernel.Normalization;

namespace Aml.Core.PublicTextReading.Ages;

/// <summary>
/// The age expressions of a sentence naming a Profile person that no closed form read: the item is then not read
/// completely, and one within reach of a mention gives uncertain spans, never wider than the expression
/// (extraction-and-normalization.md#ages-in-source-text).
/// </summary>
internal static partial class UnreadAges
{
    private const int CjkReach = 12, EnglishReach = 24, WalkReach = 16, Indefinite = 9;
    private const string Walked = StatedAgeForms.RangeCharacters + StatedAgeForms.ChoiceCharacters + "、.．／足周週" + VagueWords;
    private const string VagueWords = "多餘余幾數";

    [GeneratedRegex("[0-9]+")]
    private static partial Regex AsciiRun();

    // Maximal runs of ASCII digits or of Chinese numerals.
    [GeneratedRegex($"[0-9]+|[{StatedAgeForms.CjkNumerals}]+")]
    private static partial Regex NumberRun();

    // Numbers an English expression links (to, or, and, a dash, a slash); only a range of two joins into one span.
    [GeneratedRegex(@"^\s*(?:[-–—~〜～/]|-?\s*(?:to|or|and)\s*-?)\s*$", RegexOptions.IgnoreCase)]
    private static partial Regex EnglishLink();

    [GeneratedRegex(@"^\s*(?:[-–—~〜～]|-?\s*to\s*-?)\s*$", RegexOptions.IgnoreCase)]
    private static partial Regex EnglishRange();

    // One range mark between two numbers, the first with its own unit or not (30至40歲, 30歲至40歲).
    [GeneratedRegex(@"^\s*(?:[歲岁]\s*)?[至到～〜~\-－—–]\s*$")]
    private static partial Regex ChineseRange();

    // Between the number at the unit and the unit: a decimal's fraction, 足周週, a vague word, white space.
    [GeneratedRegex(@"^(?:[.．][0-9]+)?\s*[足周週多餘余幾數]*\s*$")]
    private static partial Regex AtUnit();

    // A number joined to another by a range mark, dot, slash or hyphen is part of a chain (2026-03-01, 114.05.20), never a range.
    [GeneratedRegex($@"[0-9{StatedAgeForms.CjkNumerals}]\s*[{Chain}]\s*$")]
    private static partial Regex ChainedLeft();

    [GeneratedRegex($@"^\s*[{Chain}]\s*[0-9{StatedAgeForms.CjkNumerals}]")]
    private static partial Regex ChainedRight();

    private const string Chain = "至到～〜~\\-－—–.．/／";

    /// <summary>
    /// <paramref name="read"/>: the characters every closed form read. Adds the spans of each unread expression next to a
    /// mention; true when the sentence holds any unread one.
    /// </summary>
    internal static bool Read(string sentence, IReadOnlyList<string> names, bool[] read, List<(int Low, int High)> intervals)
    {
        var unread = StatedAgeForms.AgeMarkers().Matches(sentence).Where(m => !read[m.Index]).ToList();
        if (unread.Count == 0) return false;
        var mentions = names.Where(n => n.Length > 0).SelectMany(n => Mentions(sentence, n)).ToList();
        var (starts, ends) = (mentions.Select(m => m.Start).Distinct().Order().ToList(), mentions.Select(m => m.End).Distinct().Order().ToList());
        var cover = sentence.Length;
        for (var i = unread.Count - 1; i >= 0; i--) Collect(sentence, unread[i], starts, ends, ref cover, intervals);
        return true;
    }

    // A unit inside the expression of a later one (the first 歲 of 30歲至40歲) is part of it: right to left, so linear. The
    // walk stops at a mention's end (李四60歲 is 60).
    private static void Collect(string sentence, Match m, List<int> starts, List<int> ends, ref int cover, List<(int Low, int High)> intervals)
    {
        var cjk = m.Value is "歲" or "岁";
        if (cjk && m.Index >= cover) return;
        var (lastEnd, nextStart) = (EndBefore(ends, m.Index), StartAfter(starts, m.Index + m.Length));
        var from = cjk ? WalkStart(sentence, m.Index, Math.Max(lastEnd, 0)) : m.Index;
        if (cjk) cover = from;
        var reach = cjk ? CjkReach : EnglishReach;
        if (!(lastEnd >= 0 && from - lastEnd < reach || nextStart >= 0 && nextStart - m.Index - m.Length < reach)) return;
        intervals.AddRange(cjk ? Chinese(sentence, from, m.Index) : English(sentence, m, lastEnd, nextStart));
    }

    private static int WalkStart(string sentence, int unit, int floor)
    {
        var from = unit;
        while (from > floor && unit - from < WalkReach && IsWalked(sentence, from - 1)) from--;
        return from;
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

    // Every number is its own age; only two numbers a range mark joins, the second at the unit, make one span (30至40歲).
    private static List<(int, int)> Chinese(string sentence, int from, int unit)
    {
        var runs = Runs(NumberRun(), sentence, from, unit);
        if (unit + 1 < sentence.Length && sentence[unit + 1] == '時' || runs.Count == 0) return []; // 45歲時: at the event
        var last = runs[^1];
        if (Number(sentence, last) is null || !AtUnit().IsMatch(sentence.AsSpan(last.Index + last.Length, unit - last.Index - last.Length))) return [];
        if (sentence.AsSpan(0, runs[0].Index).TrimEnd().EndsWith("時年", StringComparison.Ordinal)) return [];
        var joins = runs.Count >= 2 && ChineseRange().IsMatch(Between(sentence, runs[^2], last)) && !ChainedLeft().IsMatch(Before(sentence, runs[^2]));
        return Ages(sentence, runs, joins);
    }

    // The number nearest the marker on its side (after age, aged; before the others) and those linked to it, each its own
    // age, within the reach and short of a mention; two linked by a range are one span. N0s: N0 to N0+9; months, weeks, days: none.
    private static List<(int, int)> English(string sentence, Match m, int lastEnd, int nextStart)
    {
        var word = m.Value.ToLowerInvariant();
        if (char.IsAsciiDigit(word[0])) return [((word[0] - '0') * 10, (word[0] - '0') * 10 + Indefinite)];
        if (word.StartsWith("month", StringComparison.Ordinal) || word.StartsWith("week", StringComparison.Ordinal) || word.StartsWith("day", StringComparison.Ordinal)) return [];
        var after = word.StartsWith("age", StringComparison.Ordinal);
        var end = m.Index + m.Length;
        var (from, to) = after ? (end, Math.Min(end + EnglishReach, nextStart >= 0 ? nextStart : sentence.Length)) : (Math.Max(m.Index - EnglishReach, Math.Max(lastEnd, 0)), m.Index);
        var runs = Runs(AsciiRun(), sentence, from, to);
        if (!after) runs.Reverse();
        if (runs.Count == 0 || Number(sentence, runs[0]) is null) return [];
        var linked = 1;
        while (linked < runs.Count && EnglishLink().IsMatch(Between(sentence, runs[linked - 1], runs[linked]))) linked++;
        var chain = runs.Take(linked).OrderBy(r => r.Index).ToList();
        var joins = linked == 2 && EnglishRange().IsMatch(Between(sentence, chain[0], chain[1]))
            && !ChainedLeft().IsMatch(Before(sentence, chain[0])) && !ChainedRight().IsMatch(After(sentence, chain[1]));
        return Ages(sentence, chain, joins);
    }

    // In text order; a decimal's fraction dropped (2.5 is 2).
    private static List<Match> Runs(Regex run, string sentence, int from, int to)
    {
        var runs = new List<Match>();
        for (var r = run.Match(sentence, from, Math.Max(0, to - from)); r.Success; r = r.NextMatch()) runs.Add(r);
        runs.RemoveAll(r => IsFraction(sentence, r.Index));
        return runs;
    }

    // Each number its own age, the last two one span where they join; a vague word next to a number adds nine to it.
    private static List<(int, int)> Ages(string sentence, List<Match> runs, bool joins)
    {
        var ages = runs.Select(r => Number(sentence, r) is { } n ? ((int, int)?)(n, n + (Vague(sentence, r) ? Indefinite : 0)) : null).ToList();
        var joined = joins && ages[^2] is { } low && ages[^1] is { } high ? ((int, int)?)(Math.Min(low.Item1, high.Item1), Math.Max(low.Item2, high.Item2)) : null;
        return joined is { } span ? [.. ages.Take(ages.Count - 2).OfType<(int, int)>(), span] : [.. ages.OfType<(int, int)>()];
    }

    private static bool Vague(string sentence, Match r) =>
        r.Index > 0 && VagueWords.Contains(sentence[r.Index - 1], StringComparison.Ordinal)
        || r.Index + r.Length < sentence.Length && VagueWords.Contains(sentence[r.Index + r.Length], StringComparison.Ordinal);

    private static ReadOnlySpan<char> Between(string sentence, Match a, Match b) =>
        a.Index < b.Index ? sentence.AsSpan(a.Index + a.Length, b.Index - a.Index - a.Length) : Between(sentence, b, a);

    private static ReadOnlySpan<char> Before(string sentence, Match r) => sentence.AsSpan(Math.Max(0, r.Index - 8), Math.Min(8, r.Index));

    private static ReadOnlySpan<char> After(string sentence, Match r) => sentence.AsSpan(r.Index + r.Length, Math.Min(8, sentence.Length - r.Index - r.Length));

    // An ASCII run cut by its window touches a digit, so it is no number.
    private static int? Number(string sentence, Match run) =>
        char.IsAsciiDigit(run.Value[0]) && TextCharacters.TouchesDecimalDigit(sentence, run.Index, run.Length) ? null
            : StatedAgeValue.Plausible(ChineseNumerals.Parse(run.Value));

    private static bool IsFraction(string sentence, int at) => at >= 2 && sentence[at - 1] is '.' or '．' && char.IsAsciiDigit(sentence[at - 2]);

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

using System.Globalization;
using System.Text.RegularExpressions;
using Aml.Core.PublicTextReading.NamedPersons;
using Aml.Core.SharedKernel;
using Aml.Core.SharedKernel.Normalization;
using static Aml.Core.PublicTextReading.Ages.StatedAgeWording;

namespace Aml.Core.PublicTextReading.Ages;

internal enum NumberKind { Number, Year, Duration, Link, Other }

internal readonly record struct NumberToken(NumberKind Kind, int Index, int End, int? Age);

/// <summary>One sentence's numbers and what stands between each two, each given its kind in <see cref="Classify"/> alone, and
/// the chains the kinds make (identity-rules.md#age-stated-in-a-source).</summary>
internal sealed partial class NumberChains
{
    private const int FirstYear = 1900, LastYear = 2100, YearDigits = 4;
    private const char LastLatin = '\u024F', LatinAdditional = '\u1E00', LastLatinAdditional = '\u1EFF';

    [GeneratedRegex($"[0-9]+(?:[{DecimalPoints}][0-9]+)*|[{CjkNumerals}]+")]
    private static partial Regex NumberRun();

    [GeneratedRegex("[0-9]+")]
    private static partial Regex DigitGroup();

    [GeneratedRegex($@"^(?:[{RangeSymbols}{ListCommas}{ChoiceSymbols}{RangeWords}{ChoiceWords}\s]|(?<![a-z])(?:{EnglishLinks})(?![a-z]))*$", RegexOptions.IgnoreCase)]
    private static partial Regex LinkMaterial();

    [GeneratedRegex($@"\G(?:\s*|[{Hyphens}])(?:{Month}|{Week}|{Day})s?\b", RegexOptions.IgnoreCase)]
    private static partial Regex DurationUnit();

    [GeneratedRegex($@"\G\s*[{VagueWords}{Plus}{FullYearMarks}]?\s*[{AgeUnits}]")]
    private static partial Regex AgeUnitAfter();

    // Numbers at the even positions, what stands between two at the odd ones.
    private readonly List<NumberToken> _tokens;
    private readonly List<int> _numberStarts;
    private readonly int[] _chainStart, _chainEnd;

    internal List<int> MentionStarts { get; }
    internal List<int> MentionEnds { get; }

    private NumberChains(List<NumberToken> tokens, List<int> mentionStarts, List<int> mentionEnds)
    {
        (_tokens, MentionStarts, MentionEnds) = (tokens, mentionStarts, mentionEnds);
        _numberStarts = [.. tokens.Where((_, p) => p % 2 == 0).Select(t => t.Index)];
        (_chainStart, _chainEnd) = (new int[tokens.Count], new int[tokens.Count]);
        for (var p = 0; p < tokens.Count; p += 2) _chainStart[p] = p >= 2 && Joins(p - 2) ? _chainStart[p - 2] : p;
        for (var p = tokens.Count - 1; p >= 0; p -= 2) _chainEnd[p] = Joins(p) ? _chainEnd[p + 2] : p;
    }

    internal static NumberChains Of(string sentence, IReadOnlyList<string> names)
    {
        var mentions = names.Where(n => n.Length > 0).SelectMany(n => SearchedNameForms.Occurrences(sentence, n).Select(at => (Start: at, End: at + n.Length)))
            .Where(o => IsMention(sentence, o.Start, o.End)).ToList();
        var inMention = new bool[sentence.Length];
        foreach (var (start, end) in mentions) Array.Fill(inMention, true, start, end - start);
        return new(Classify(sentence, inMention), [.. mentions.Select(m => m.Start).Distinct().Order()], [.. mentions.Select(m => m.End).Distinct().Order()]);
    }

    // No mention: a Latin form inside a Latin word (ou in about; 被告John stays one), or one lower-case word (more, he).
    private static bool IsMention(string sentence, int start, int end) =>
        !(IsLatin(sentence[start]) && start > 0 && IsLatin(sentence[start - 1]))
        && !(IsLatin(sentence[end - 1]) && end < sentence.Length && IsLatin(sentence[end]))
        && !sentence[start..end].All(char.IsLower);

    private static bool IsLatin(char c) => char.IsLetter(c) && (c <= LastLatin || c is >= LatinAdditional and <= LastLatinAdditional);

    internal NumberToken this[int position] => _tokens[position];

    internal int ChainStart(int position) => _chainStart[position];

    internal IEnumerable<int> Chain(int position) =>
        Enumerable.Range(0, (_chainEnd[position] - _chainStart[position]) / 2 + 1).Select(i => _chainStart[position] + 2 * i);

    /// <summary>A closed form's number in a chain of two or more, or inside a longer number, is not read.</summary>
    internal bool IsLinked(Group n)
    {
        var k = _numberStarts.BinarySearch(n.Index);
        if (k < 0) return ~k > 0 && _tokens[2 * (~k - 1)].End > n.Index;
        return _tokens[2 * k].End != n.Index + n.Length || _chainStart[2 * k] != _chainEnd[2 * k];
    }

    internal List<int> Within(int from, int to)
    {
        var positions = new List<int>();
        for (var k = Lower(from); k < _numberStarts.Count && _numberStarts[k] < to; k++) positions.Add(2 * k);
        return positions;
    }

    internal bool IsYearAt(int at) => Containing(at) is { } p && _tokens[p].Kind == NumberKind.Year;

    internal int StartOf(int at) => Containing(at) is { } p ? _tokens[p].Index : at;

    private int? Containing(int at) => Lower(at + 1) - 1 is var k && k >= 0 && _tokens[2 * k].End > at ? 2 * k : null;

    private int Lower(int at) => _numberStarts.BinarySearch(at) is var k && k < 0 ? ~k : k;

    private bool Joins(int p) =>
        p + 2 < _tokens.Count && _tokens[p].Kind == NumberKind.Number && _tokens[p + 1].Kind == NumberKind.Link && _tokens[p + 2].Kind == NumberKind.Number;

    // Every exception is decided here alone, each as narrow as it can be: a four-digit year, a duration, a weekday or a part
    // (之一), a numeral inside a mention. When in doubt a number is a Number; a mention never decides a gap.
    private static List<NumberToken> Classify(string sentence, bool[] inMention)
    {
        var numbers = NumberRun().Matches(sentence).SelectMany(r => Numbers(sentence, r, inMention)).Where(t => !inMention.AsSpan(t.Index, t.End - t.Index).Contains(true)).ToList();
        return [.. numbers.SelectMany((t, i) => i == 0 ? new[] { t } : new[] { Between(sentence, numbers[i - 1].End, t.Index), t })];
    }

    // A dotted run holding a year (2024.05.01) is its groups apart, the dots between them no link.
    private static IEnumerable<NumberToken> Numbers(string sentence, Match run, bool[] inMention) =>
        !char.IsAsciiDigit(run.Value[0]) ? Numeral(sentence, run, inMention)
        : DigitGroup().Matches(run.Value).Any(g => IsYear(sentence, run.Index + g.Index, g.Value)) ? DigitGroup().Matches(run.Value).Select(g => Digits(sentence, run.Index + g.Index, g.Value))
        : [Digits(sentence, run.Index, run.Value)];

    private static bool IsYear(string sentence, int at, string group) =>
        group.Length == YearDigits && group.All(char.IsAsciiDigit) && !TextCharacters.TouchesDecimalDigit(sentence, at, group.Length)
        && int.Parse(group, CultureInfo.InvariantCulture) is >= FirstYear and <= LastYear;

    private static NumberToken Digits(string sentence, int at, string digits) =>
        TextCharacters.TouchesDecimalDigit(sentence, at, digits.Length) ? Number(sentence, at, digits.Length, null)
            : IsYear(sentence, at, digits) ? new(NumberKind.Year, at, at + digits.Length, null)
            : Number(sentence, at, digits.Length, ChineseNumerals.Parse(digits.Split(DecimalPoints.ToCharArray())[0]));

    private static IEnumerable<NumberToken> Numeral(string sentence, Match run, bool[] inMention) =>
        IsOrdinal(sentence, run, inMention) ? [] : [Number(sentence, run.Index, run.Length, ChineseNumerals.Parse(run.Value))];

    // 週三, 星期五, 之一; never after a word inside a mention (林文周八) nor before an age unit (之五歲).
    private static bool IsOrdinal(string sentence, Match run, bool[] inMention) =>
        run.Length == 1 && !AgeUnitAfter().IsMatch(sentence, run.Index + 1)
        && (Weekdays.Contains(run.Value[0], StringComparison.Ordinal) && WeekWords.Any(w => After(sentence, run.Index, w, inMention))
            || run.Value == FirstNumeral && After(sentence, run.Index, PartWord, inMention));

    private static bool After(string sentence, int at, string word, bool[] inMention) =>
        sentence.AsSpan(0, at).EndsWith(word, StringComparison.Ordinal) && !inMention.AsSpan(at - word.Length, word.Length).Contains(true);

    private static NumberToken Number(string sentence, int at, int length, int? value) =>
        DurationUnit().IsMatch(sentence, at + length) ? new(NumberKind.Duration, at, at + length, null)
            : new(NumberKind.Number, at, at + length, StatedAgeValue.Plausible(value));

    private static NumberToken Between(string sentence, int from, int to) =>
        new(LinkMaterial().IsMatch(sentence.AsSpan(from, to - from)) ? NumberKind.Link : NumberKind.Other, from, to, null);
}

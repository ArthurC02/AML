using System.Globalization;
using System.Text.RegularExpressions;
using Aml.Core.PublicTextReading.NamedPersons;
using Aml.Core.SharedKernel.Normalization;
using Aml.Core.SharedKernel.TextCleaning;
using static Aml.Core.PublicTextReading.Ages.StatedAgeWording;

namespace Aml.Core.PublicTextReading.Ages;

internal enum NumberKind { Number, Year, Duration, Link, Other }

internal readonly record struct NumberToken(NumberKind Kind, int Index, int End, int? Age);

internal sealed partial class NumberChains
{
    private const int FirstYear = 1900, LastYear = 2100, YearDigits = 4;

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

    private readonly List<NumberToken> _tokens;
    private readonly List<int> _numberStarts;
    private readonly int[] _chainStart, _chainEnd;

    private readonly HashSet<(int Start, int End)> _mentions;

    internal List<int> MentionStarts { get; }
    internal List<int> MentionEnds { get; }

    internal string Sentence { get; }

    private NumberChains(string sentence, List<NumberToken> tokens, List<(int Start, int End)> mentions)
    {
        (Sentence, _tokens, _mentions) = (sentence, tokens, [.. mentions]);
        (MentionStarts, MentionEnds) = ([.. mentions.Select(m => m.Start).Distinct().Order()], [.. mentions.Select(m => m.End).Distinct().Order()]);
        _numberStarts = [.. tokens.Where((_, p) => p % 2 == 0).Select(t => t.Index)];
        (_chainStart, _chainEnd) = (new int[tokens.Count], new int[tokens.Count]);
        for (var p = 0; p < tokens.Count; p += 2) _chainStart[p] = p >= 2 && Joins(p - 2) ? _chainStart[p - 2] : p;
        for (var p = tokens.Count - 1; p >= 0; p -= 2) _chainEnd[p] = Joins(p) ? _chainEnd[p + 2] : p;
    }

    internal static NumberChains Of(string sentence, IReadOnlyList<string> names)
    {
        var mentions = SearchedNameForms.Mentions(sentence, names);
        var inMention = new bool[sentence.Length];
        foreach (var (start, end) in mentions) Array.Fill(inMention, true, start, end - start);
        return new(sentence, Classify(sentence, inMention), mentions);
    }

    internal bool IsMention(Group name) => _mentions.Contains((name.Index, name.Index + name.Length));

    internal NumberToken this[int position] => _tokens[position];

    internal int ChainStart(int position) => _chainStart[position];

    internal IEnumerable<int> Chain(int position) =>
        Enumerable.Range(0, (_chainEnd[position] - _chainStart[position]) / 2 + 1).Select(i => _chainStart[position] + 2 * i);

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

    private static List<NumberToken> Classify(string sentence, bool[] inMention)
    {
        var numbers = NumberRun().Matches(sentence).SelectMany(r => Numbers(sentence, r, inMention)).Where(t => !inMention.AsSpan(t.Index, t.End - t.Index).Contains(true)).ToList();
        return [.. numbers.SelectMany((t, i) => i == 0 ? new[] { t } : new[] { Between(sentence, numbers[i - 1].End, t.Index), t })];
    }

    private static IEnumerable<NumberToken> Numbers(string sentence, Match run, bool[] inMention)
    {
        if (!char.IsAsciiDigit(run.Value[0])) return Numeral(sentence, run, inMention);
        var groups = DigitGroup().Matches(run.Value);
        return groups.Any(g => IsYear(sentence, run.Index + g.Index, g.Value))
            ? groups.Select(g => Digits(sentence, run.Index + g.Index, g.Value)) : [Digits(sentence, run.Index, run.Value)];
    }

    private static bool IsYear(string sentence, int at, string group) =>
        group.Length == YearDigits && group.All(char.IsAsciiDigit) && !TextCharacters.TouchesDecimalDigit(sentence, at, group.Length)
        && int.Parse(group, CultureInfo.InvariantCulture) is >= FirstYear and <= LastYear;

    private static NumberToken Digits(string sentence, int at, string digits)
    {
        var number = new NumberToken(NumberKind.Number, at, at + digits.Length, null);
        if (TextCharacters.TouchesDecimalDigit(sentence, at, digits.Length)) return NumberOrDuration(sentence, number);
        if (IsYear(sentence, at, digits)) return number with { Kind = NumberKind.Year };
        return NumberOrDuration(sentence, number with { Age = Age(digits.Split(DecimalPoints.ToCharArray())[0]) });
    }

    private static IEnumerable<NumberToken> Numeral(string sentence, Match run, bool[] inMention) =>
        IsOrdinal(sentence, run, inMention) ? [] : [NumberOrDuration(sentence, new(NumberKind.Number, run.Index, run.Index + run.Length, Age(run.Value)))];

    private static bool IsOrdinal(string sentence, Match run, bool[] inMention) =>
        run.Length == 1 && !AgeUnitAfter().IsMatch(sentence, run.Index + 1)
        && (Weekdays.Contains(run.Value[0], StringComparison.Ordinal) && WeekWords.Any(w => IsAfter(sentence.AsSpan(0, run.Index), w, inMention))
            || run.Value == FirstNumeral && IsAfter(sentence.AsSpan(0, run.Index), PartWord, inMention));

    private static bool IsAfter(ReadOnlySpan<char> before, string word, bool[] inMention) =>
        before.EndsWith(word, StringComparison.Ordinal) && !inMention.AsSpan(before.Length - word.Length, word.Length).Contains(true);

    private static int? Age(string number) => StatedAgeValue.Plausible(ChineseNumerals.Parse(number));

    private static NumberToken NumberOrDuration(string sentence, NumberToken number) =>
        DurationUnit().IsMatch(sentence, number.End) ? number with { Kind = NumberKind.Duration, Age = null } : number;

    private static NumberToken Between(string sentence, int from, int to) =>
        new(LinkMaterial().IsMatch(sentence.AsSpan(from, to - from)) ? NumberKind.Link : NumberKind.Other, from, to, null);
}

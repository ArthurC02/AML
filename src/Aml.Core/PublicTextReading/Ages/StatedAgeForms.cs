using System.Text.RegularExpressions;
using Aml.Core.SharedKernel.Normalization;
using Aml.Core.SharedKernel.TextCleaning;
using static Aml.Core.PublicTextReading.Ages.StatedAgeWording;

namespace Aml.Core.PublicTextReading.Ages;

internal static partial class StatedAgeForms
{
    internal const int MaxAge = 120;
    private const int MinAge = 1;

    internal const string AsciiDigits = "(?<!\\d)[0-9]+(?!\\d)";
    internal const string CjkAgeNumber = $"[{CjkNumerals}]{{1,5}}";
    internal const string AgeNumber = $"(?<n>{AsciiDigits}|{CjkAgeNumber})";
    internal const string ThreeDigits = "(?<!\\d)[0-9]{1,3}(?!\\d)";
    internal const string IdentifierAgeNumber = $"(?:{ThreeDigits}|{CjkAgeNumber})";
    internal const string AgeUnit = $"\\s?[{FullYearMarks}]?[{AgeUnits}]";

    private const string Terminator = $"[{AgeEnds}]|$";
    private const string EnglishEnd = $"(?=\\s?(?:[{EnglishEnds}]|\\{FullStop}(?![0-9]))|\\s*$)";
    internal const string YearOld = $"[{Dashes}]{Year}[{Dashes}]{Old}";

    private const string GenderFirst = $"(?:[{Genders}][{GenderSeparators}]\\s?|(?<=[\\s{AfterNameOpeners}])[{Genders}]\\s?)?";

    [GeneratedRegex($"[{AgeUnits}]|\\b{Age}d?\\b|\\b{Year}s?[{Dashes}\\s]{Old}\\b|\\b{YearsOldShort}\\b|\\b(?:{Month}s?|{Week}s?|{Day}s?)[{Dashes}\\s]{Old}\\b|(?<![0-9])[1-9]0s\\b", RegexOptions.IgnoreCase)]
    internal static partial Regex AgeMarkers();

    internal static Regex AgeAfterName(string name)
    {
        var n = NamePattern(name);
        return new Regex(
            $@"{n}\s?[{AfterNameOpeners}]?\s?{GenderFirst}(?:{ThisYear}|{Now}|(?<event>{EventBeforeNumber}))?\s?{AgeNumber}{AgeUnit}(?:(?<event>{EventAfterUnit})|(?={Terminator}))"
            + $@"|{n}{Comma}?\s+{Age}d\s+(?<n>{AsciiDigits}){EnglishEnd}|{n}\s?\{OpenBracket}\s?{Age}d\s+(?<n>{AsciiDigits})\s?\{CloseBracket}"
            + $@"|{n}{Comma}\s?(?<n>{AsciiDigits})\s+{Year}s?\s+{Old}{EnglishEnd}",
            RegexOptions.IgnoreCase);
    }

    internal static Regex AgeBeforeName(string name)
    {
        var n = NamePattern(name);
        return new Regex($@"(?:(?<event>{EventBeforeNumber})\s?)?{AgeNumber}{AgeUnit}{Possessive}?{n}|\b(?<n>{AsciiDigits}){YearOld}\s+{n}", RegexOptions.IgnoreCase);
    }

    internal static StatedAge? Stated(Match m, bool uncertain) =>
        m.Success && Plausible(m.Groups["n"].Value) is { } age ? new StatedAge(age, m.Groups["event"].Success, uncertain) : null;

    internal static int? Plausible(string number) => ChineseNumerals.Parse(number) is { } age and >= MinAge and <= MaxAge ? age : null;

    internal static bool TouchesOtherDigit(string text, Group n) =>
        n.Success && n.Length > 0 && char.IsAsciiDigit(n.Value[0]) && TextCharacters.TouchesDecimalDigit(text, n.Index, n.Length);

    private static string NamePattern(string name) =>
        $"(?:{string.Concat(QuotePairs.Select(p => $"{Regex.Escape(p[..1])}(?<name>{Regex.Escape(name)}){Regex.Escape(p[1..])}|"))}(?<name>{Regex.Escape(name)}))";
}

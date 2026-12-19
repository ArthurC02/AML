using System.Text.RegularExpressions;
using static Aml.Core.PublicTextReading.Ages.StatedAgeWording;

namespace Aml.Core.PublicTextReading.Ages;

/// <summary>
/// The closed forms of a stated age (extraction-and-normalization.md#ages-in-source-text), composed from
/// <see cref="StatedAgeWording"/>: an age is read only in one of these shapes; any other age-like expression next to the
/// name is unread (<see cref="SentenceAges"/>).
/// </summary>
internal static partial class StatedAgeForms
{
    // [0-9] reads ASCII digits only; the \d lookarounds refuse a run touching any script's digit (extraction-and-normalization.md#text-cleaning).
    internal const string AsciiDigits = "(?<!\\d)[0-9]+(?!\\d)";
    internal const string CjkAgeNumber = $"[{CjkNumerals}]{{1,5}}";
    internal const string AgeNumber = $"(?<n>{AsciiDigits}|{CjkAgeNumber})";
    internal const string ThreeDigits = "(?<!\\d)[0-9]{1,3}(?!\\d)";
    internal const string IdentifierAgeNumber = $"(?:{ThreeDigits}|{CjkAgeNumber})";
    internal const string AgeUnit = $"\\s?[{FullYearMarks}]?[{AgeUnits}]";

    private const string Terminator = $"[{AgeEnds}]|$";
    // A full stop ends it, a decimal point (3.5) does not.
    private const string EnglishEnd = $"(?=\\s?(?:[{EnglishEnds}]|\\{FullStop}(?![0-9]))|\\s*$)";
    internal const string YearOld = $"[{Dashes}]{Year}[{Dashes}]{Old}";

    private const string GenderFirst = $"(?:[{Genders}][{GenderSeparators}]\\s?)?";

    private const string WordBefore = $@"(?<![\p{{L}}\p{{M}}\p{{Nd}}{WordJoiners}])", WordAfter = $@"(?![\p{{L}}\p{{M}}\p{{Nd}}{WordJoiners}])";

    // Every age expression holds one of these; a decade (40s) not inside a year (1990s).
    [GeneratedRegex($"[{AgeUnits}]|\\b{Age}d?\\b|\\b{Year}s?[{Dashes}\\s]{Old}\\b|\\b{YearsOldShort}\\b|\\b(?:{Month}s?|{Week}s?|{Day}s?)[{Dashes}\\s]{Old}\\b|(?<![0-9])[1-9]0s\\b", RegexOptions.IgnoreCase)]
    internal static partial Regex AgeMarkers();

    internal static Regex AgeAfterName(string name, bool asWord)
    {
        var n = NamePattern(name, asWord);
        return new Regex(
            $@"{n}\s?[{AfterNameOpeners}]?\s?{GenderFirst}(?:{ThisYear}|{Now}|(?<event>{EventBeforeNumber}))?\s?{AgeNumber}{AgeUnit}(?:(?<event>{EventAfterUnit})|(?={Terminator}))"
            + $@"|{n}{Comma}?\s+{Age}d\s+(?<n>{AsciiDigits}){EnglishEnd}|{n}\s?\{OpenBracket}\s?{Age}d\s+(?<n>{AsciiDigits})\s?\{CloseBracket}"
            + $@"|{n}{Comma}\s?(?<n>{AsciiDigits})\s+{Year}s?\s+{Old}{EnglishEnd}",
            RegexOptions.IgnoreCase);
    }

    /// <summary>The number of a Chinese form must start a clause: <see cref="SentenceAges"/> checks what stands before it.</summary>
    internal static Regex AgeBeforeName(string name, bool asWord)
    {
        var n = NamePattern(name, asWord);
        return new Regex($@"(?:(?<event>{EventBeforeNumber})\s?)?{AgeNumber}{AgeUnit}{Possessive}?{n}|\b(?<n>{AsciiDigits}){YearOld}\s+{n}", RegexOptions.IgnoreCase);
    }

    private static string NamePattern(string name, bool asWord) => asWord ? $"{WordBefore}{Regex.Escape(name)}{WordAfter}" : Regex.Escape(name);
}

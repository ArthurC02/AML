using System.Text.RegularExpressions;

namespace Aml.Core.PublicTextReading.Ages;

/// <summary>
/// The closed forms of a stated age (extraction-and-normalization.md#ages-in-source-text): an age is read only in one of
/// these shapes; any other age-like expression next to the name is unread (<see cref="SentenceAges"/>).
/// </summary>
internal static partial class StatedAgeForms
{
    // [0-9], not \d: extraction-and-normalization.md#text-cleaning.
    internal const string AsciiDigits = "(?<!\\d)[0-9]+(?!\\d)";
    internal const string CjkNumerals = "〇零一二兩三四五六七八九十廿卅百";
    internal const string AgeNumber = $"(?<n>{AsciiDigits}|[{CjkNumerals}]{{1,5}})";
    internal const string AgeUnit = "\\s?(?:足|周|週)?[歲岁]";
    // Every range mark, the en dash included: 30至40, 30–40.
    internal const string RangeMarks = "至到～~\\-－—–";
    // The same as plain characters, with 〜 and +; and the marks that join a choice of numbers (30或40歲). Reading folds no
    // punctuation, so each mark stands with its fullwidth twin.
    internal const string Plus = "+＋";
    internal const string RangeCharacters = "至到～〜~-－—–" + Plus;
    internal const string ChoiceCharacters = "和或及與跟/／";
    // Before an age before the name: what starts a clause; any other symbol leaves it unread (SentenceAges.StartsClause).
    internal const string ClauseStarts = "，,。；;：:！？!?（(「『【[《〈“‘\"";
    // Letters that join numbers, so no age before the name follows them (30及40歲的, 30歲至40歲的).
    internal const string NotBeforeAge = "至到和或及與跟歲岁";

    // What may follow the unit of an age read after the name: a clause or bracket end.
    private const string Terminator = "[）)，,、；;！？!?\\r\\n]|$";
    // A full stop ends it, a decimal point (3.5) does not.
    private const string EnglishEnd = "(?=\\s?(?:[,)]|\\.(?![0-9]))|\\s*$)";

    private const string GenderFirst = "(?:[男女][，,、]\\s?)?";

    private const string WordBefore = @"(?<![\p{L}\p{M}\p{Nd}'’-])", WordAfter = @"(?![\p{L}\p{M}\p{Nd}'’-])";

    // Every age expression holds one of these; a decade (40s) not inside a year (1990s).
    [GeneratedRegex("[歲岁]|\\baged?\\b|\\byears?[-\\s]old\\b|\\by/o\\b|\\b(?:months?|weeks?|days?)[-\\s]old\\b|(?<![0-9])[1-9]0s\\b", RegexOptions.IgnoreCase)]
    internal static partial Regex AgeMarkers();

    internal static Regex AgeAfterName(string name, bool asWord)
    {
        var n = NamePattern(name, asWord);
        return new Regex(
            $@"{n}\s?[（(，,]?\s?{GenderFirst}(?:今年|現年|(?<event>時年))?\s?{AgeNumber}{AgeUnit}(?:(?<event>時)|(?={Terminator}))"
            + $@"|{n},?\s+aged\s+(?<n>{AsciiDigits}){EnglishEnd}|{n}\s?\(\s?aged\s+(?<n>{AsciiDigits})\s?\)|{n},\s?(?<n>{AsciiDigits})\s+years?\s+old{EnglishEnd}",
            RegexOptions.IgnoreCase);
    }

    /// <summary>The number of a Chinese form must start a clause: <see cref="SentenceAges"/> checks what stands before it.</summary>
    internal static Regex AgeBeforeName(string name, bool asWord)
    {
        var n = NamePattern(name, asWord);
        return new Regex($@"(?:(?<event>時年)\s?)?{AgeNumber}{AgeUnit}的?{n}|\b(?<n>{AsciiDigits})-year-old\s+{n}", RegexOptions.IgnoreCase);
    }

    private static string NamePattern(string name, bool asWord) => asWord ? $"{WordBefore}{Regex.Escape(name)}{WordAfter}" : Regex.Escape(name);
}

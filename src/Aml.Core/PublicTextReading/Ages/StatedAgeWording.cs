namespace Aml.Core.PublicTextReading.Ages;

/// <summary>The age reading's words and marks, its language part; reading folds no punctuation, so a fullwidth mark stands beside its ASCII twin.</summary>
internal static class StatedAgeWording
{
    internal const string AgeUnits = "歲岁";
    internal const string CjkNumerals = "〇零一二兩三四五六七八九十廿卅百";
    internal const string Weekdays = "一二三四五六", PartWord = "之", FirstNumeral = "一";
    internal static readonly string[] WeekWords = ["週", "周", "星期", "禮拜"];
    internal const string FullYearMarks = "足周週";
    internal const string ThisYear = "今年", Now = "現年";
    internal const string EventBeforeNumber = "時年", EventAfterUnit = "時";
    internal const string Genders = "男女", GenderSeparators = "，,、";
    internal const string AfterNameOpeners = "（(，,";
    internal const string Possessive = "的";

    internal const string ClosesAfterPossessive = "。，；：！？、）」』”.,;:!?)";

    internal static readonly string[] QuotePairs = ["“”", "\"\"", "「」", "『』", "＂＂"];

    /// <summary>What may follow the unit of an age read after the name: a clause end or a bracket (regex class content).</summary>
    internal const string AgeEnds = "（(）)，,、；;！？!?\\r\\n";

    internal const string ClauseStarts = "，,。；;：:！？!?（(「『【[《〈“‘\"";

    internal const string RangeWords = "至到", ChoiceWords = "和或及與跟";
    internal const string Plus = "+＋";

    /// <summary>Every hyphen, minus and dash; the hyphen first, so a character class reads it literally.</summary>
    internal const string Hyphens = "-‐‑", Dashes = Hyphens + "‒–—―−－";

    internal const string RangeSymbols = Dashes + "～〜~";

    internal const string ChoiceSymbols = "/／&＆";
    internal const string ListCommas = ",，" + ListMark;
    internal const string RangeCharacters = RangeWords + RangeSymbols + Plus;
    internal const string ChoiceCharacters = ChoiceWords + ChoiceSymbols;

    /// <summary>Letters that join numbers, so no age before the name follows them (30及40歲的, 30歲至40歲的).</summary>
    internal const string NotBeforeAge = RangeWords + ChoiceWords + AgeUnits;

    internal const string VagueWords = "多餘余幾數";

    internal const string ListMark = "、", DecimalPoints = ".．";

    internal const string Age = "age", Year = "year", Old = "old", YearsOldShort = "y/o";
    internal const string Month = "month", Week = "week", Day = "day";
    internal static readonly string[] ShortUnits = [Month, Week, Day];

    internal const string Comma = ",", OpenBracket = "(", CloseBracket = ")", FullStop = ".";
    internal const string FullwidthComma = "，", FullwidthCloseBracket = "）", Semicolon = ";";
    internal const string EnglishEnds = Comma + CloseBracket + FullwidthComma + FullwidthCloseBracket + Semicolon;

    internal const string To = "to", Or = "or", And = "and", Through = "through", Thru = "thru";
    internal const string EnglishLinks = To + "|" + Or + "|" + And + "|" + Through + "|" + Thru;

    internal static readonly HashSet<string> RangeOrApproximation = new(
        [To, Or, And, Through, Thru, "about", "nearly", "almost", "over", "under", "around", "approximately", "roughly", "least", "than", "circa", "some", "approx"],
        StringComparer.OrdinalIgnoreCase);
}

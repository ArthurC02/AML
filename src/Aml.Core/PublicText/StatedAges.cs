using System.Text.RegularExpressions;
using Aml.Core.Normalization;

namespace Aml.Core.PublicText;

internal static partial class StatedAges
{
    // 足歲, 周歲 and 週歲 mean 歲; 40多歲 never matches, so approximate ages drop out.
    private const string AgeNumber = "(?<n>\\d+|[〇零一二兩三四五六七八九十廿卅百]{1,5})";
    private const string AgeUnit = "\\s?(?:足|周|週)?[歲岁]";
    private const string NotThresholdOrApproximation = "(?<![\\d〇零一二兩三四五六七八九十廿卅百]|滿|約|逾|近|超過|未滿|年滿)";
    private const string Respectively = "分別";

    // 張文華（男，45歲）: a gender may stand before the age in the bracket after the name.
    private const string GenderFirst = "(?:[男女][，,、]\\s?)?";

    private const int MaxNames = 100;

    /// <summary>
    /// "張文華（45歲）", "張文華今年四十五歲", "45歲的張文華", "Chang Wen-Hua, aged 45", "45-year-old Chang Wen-Hua",
    /// "Chang Wen-Hua, 45 years old", "甲、乙分別為 44 歲、45 歲" (one age per person, in order); within one sentence and
    /// adjacent to the name. An age carries its unit (歲, 岁, aged, year-old, years old): a bare "(45)" after a name may be a
    /// footnote or a party's number and is no age. Only 1 to 120 is an age.
    /// </summary>
    internal static int? FindStatedAge(string text, IEnumerable<string> names) => Find(text, names)?.Age;

    /// <summary>
    /// A name form a stated value may conclude by: a CJK name of three characters or more (a shorter one may sit inside
    /// another person's name, 文華 in 張文華) that names somebody, or any other name, matched as a whole word. An anonymised
    /// form (林姓男子, 歐陽男) or a masked one (歐陽○明, 王某某) fits anyone of that surname and is never full.
    /// </summary>
    internal static bool IsFullForm(string name) =>
        IsCjkName(name) ? name.Count(CjkText.IsCjk) >= MinFullCjkForm && !NamesNobody(name) : !NameComparison.HasMask(name);

    // 姓 marks an anonymised form only right after the surname (林姓男子, 歐陽姓主嫌, whatever noun follows); elsewhere it
    // is read as a given-name character, so it cannot swallow a real name by position alone.
    internal static bool NamesNobody(string name) =>
        NameComparison.HasMask(name) || CjkText.IsMasked(name) || NewsDigests.AnonymisedSurname(name) is not null
        || name.IndexOf('姓', StringComparison.Ordinal) == NewsDigests.Surname(name).Length;

    // A form of any other script or with an unrenderable, masked or anonymised character is not a full native name.
    internal static bool IsCompleteNativeName(string name) =>
        !NamesNobody(name) && NameComparison.NameKey(name).EnumerateRunes().All(CjkText.IsHanIdeograph);

    /// <summary>A name written with any CJK character: matched where it appears, since CJK text has no word boundaries.</summary>
    private static bool IsCjkName(string name) => name.Any(CjkText.IsCjk);

    private const int MinFullCjkForm = 3;

    /// <summary>The name stands alone in a Latin text: no letter, digit, hyphen or apostrophe next to it on either side.</summary>
    private const string WordBefore = @"(?<![\p{L}\p{M}\p{Nd}'’-])", WordAfter = @"(?![\p{L}\p{M}\p{Nd}'’-])";

    internal static (int Age, bool StatedAtEventTime)? Find(string text, IEnumerable<string> names, bool fullFormsOnly = false, Action? invalidAge = null)
    {
        // ponytail: the first 100 names only. Each name is a regex tried on every sentence that might hold it; a Profile of
        // thousands of aliases against a long article took minutes. Raise the cap if a real Profile needs more.
        var list = names.Where(n => n.Length > 0 && (!fullFormsOnly || IsFullForm(n))).Take(MaxNames).ToList();
        var matchers = list.Select(n => (Name: n, Regex: new Lazy<Regex>(() => AgeNextToName(n, fullFormsOnly && !IsCjkName(n)), isThreadSafe: false))).ToArray();
        foreach (var sentence in CjkText.Sentences(text))
        {
            if (AgeFromRespectivelyList(sentence, list, invalidAge) is { } each) return (each, false);
            if (!AgeMarker().IsMatch(sentence)) continue;
            foreach (var (name, regex) in matchers)
            {
                if (!CanAppearIn(sentence, name)) continue;
                foreach (Match match in regex.Value.Matches(sentence))
                {
                    if (StatedAge(match) is { } found) return found;
                    invalidAge?.Invoke();
                }
            }
        }
        return null;
    }

    // Every form AgeNextToName matches holds one of these, so a sentence without any states no age.
    [GeneratedRegex("歲|岁|aged|year-old|years?\\s+old", RegexOptions.IgnoreCase)]
    private static partial Regex AgeMarker();

    // Every form holds the name, matched case-insensitively. A name of Chinese ideographs and uncased non-letters matches
    // only where it appears verbatim; any other name may match under case equivalences an ordinal search misses (İ, ß),
    // so it is always tried.
    private static bool CanAppearIn(string sentence, string name) =>
        !name.All(HasNoCaseEquivalent) || sentence.Contains(name, StringComparison.Ordinal);

    private static bool HasNoCaseEquivalent(char c) =>
        CjkText.IsCjk(c) || (!char.IsLetter(c) && char.ToUpperInvariant(c) == c && char.ToLowerInvariant(c) == c);

    private static Regex AgeNextToName(string name, bool asWord)
    {
        var n = asWord ? $"{WordBefore}{Regex.Escape(name)}{WordAfter}" : Regex.Escape(name);
        return new Regex(
            $@"{n}\s?[（(，,]?\s?{GenderFirst}(?:今年|現年|(?<event>時年))?\s?{AgeNumber}{AgeUnit}|(?:(?<event>時年)\s?)?{NotThresholdOrApproximation}{AgeNumber}{AgeUnit}的?{n}"
            + $@"|{n},?\s+aged\s+(?<n>\d+)\b|\b(?<n>\d+)-year-old\s+{n}|{n},\s?(?<n>\d+)\s+years?\s+old\b",
            RegexOptions.IgnoreCase);
    }

    // 時年 states the age at the reported event, not at the report date, after the name or before the age that precedes it.
    private static (int Age, bool StatedAtEventTime)? StatedAge(Match m) =>
        m.Success && Plausible(ChineseNumerals.Parse(m.Groups["n"].Value)) is { } age ? (age, m.Groups["event"].Success) : null;

    /// <summary>An age is read only from <see cref="MinAge"/> to <see cref="MaxAge"/>: 0, 200 or 999 next to a name is no age.</summary>
    private static int? Plausible(int? age) => age is >= MinAge and <= MaxAge ? age : null;

    internal const int MinAge = 1;
    internal const int MaxAge = 120;

    // "甲、乙分別為44歲、45歲": the names before 分別 pair up in order with the ages after it. The list must carry its unit
    // (44、45歲); bare numbers are no ages.
    private static int? AgeFromRespectivelyList(string sentence, IReadOnlyList<string> names, Action? invalidAge)
    {
        var at = sentence.IndexOf(Respectively, StringComparison.Ordinal);
        if (at <= 0) return null;
        var who = Regex.Match(sentence[..at], "[\\p{IsCJKUnifiedIdeographs}、和及與]+$").Value.Split('、', '和', '及', '與');
        var found = Regex.Matches(sentence[(at + Respectively.Length)..].TrimStart('為', ' '), $"\\G{AgeNumber}(?:{AgeUnit})?\\s?[、，,和及]?\\s?");
        if (!found.Any(m => m.Value.Contains('歲', StringComparison.Ordinal) || m.Value.Contains('岁', StringComparison.Ordinal))) return null;
        var ages = found.Select(m => Plausible(ChineseNumerals.Parse(m.Groups["n"].Value))).ToList();
        if (ages.Count != who.Length) return null;
        var index = Array.FindIndex(who, w => names.Any(n => w.EndsWith(n, StringComparison.Ordinal)));
        if (index < 0) return null;
        if (ages[index] is null) invalidAge?.Invoke();
        return ages.Any(a => a is null) ? null : ages[index];
    }
}

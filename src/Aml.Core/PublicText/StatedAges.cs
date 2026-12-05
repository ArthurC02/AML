using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using Aml.Core.Normalization;
using Aml.Core.Shared;

namespace Aml.Core.PublicText;

internal static partial class StatedAges
{
    // 足歲, 周歲 and 週歲 mean 歲; 40多歲 never matches, so approximate ages drop out. [0-9], not \d: the text is read with
    // full-width digits made half-width (４５ is 45), and \d also takes digits of other scripts, which no parser reads. A run
    // of [0-9] touching any other digit (3٥) is one mixed number, no age: its ASCII part is never read alone.
    internal const string AsciiDigits = "(?<!\\d)[0-9]+(?!\\d)";
    private const string AgeNumber = $"(?<n>{AsciiDigits}|[〇零一二兩三四五六七八九十廿卅百]{{1,5}})";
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
    /// footnote or a party's number and is no age. Only 1 to 120 is an age. The person's age only when the text states exactly
    /// one distinct certain age for the names (<see cref="FindAll"/>); several, or only uncertain ones, give none.
    /// </summary>
    internal static int? FindStatedAge(string text, IEnumerable<string> names) =>
        FindAll(text, names).Where(a => !a.Uncertain).Select(a => a.Age).Distinct().ToList() is [var one] ? one : null;

    /// <summary>
    /// A name form a stated value may conclude by: a CJK name of three characters or more (a shorter one may sit inside
    /// another person's name, 文華 in 張文華) that names somebody, or any other name, matched as a whole word. An anonymised
    /// form (林姓男子, 歐陽男) or a masked one (歐陽○明, 王某某) fits anyone of that surname and is never full. Judged on the
    /// form as searched in read text (<see cref="TextFolding.ForReading(string)"/>: 李 written U+F9E1 is a CJK character).
    /// </summary>
    internal static bool IsFullForm(string name) =>
        TextFolding.ForReading(name) is var n && (IsCjkName(n) ? n.Count(CjkText.IsCjk) >= MinFullCjkForm && !NamesNobody(n) : !NameComparison.HasMask(n));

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

    /// <summary>
    /// Every age stated next to any of the names, in every sentence, in no particular order of weight. <c>Uncertain</c>: the
    /// age stands before a name (25歲的…, 25-year-old …) that is not a whole mention (<see cref="IsWholeMention"/>: 25歲的張文華明,
    /// but also 45歲的張文華表示), so it may be another person's; it blocks and holds a pair open as any age, but never
    /// concludes (Identity.StatedAgeCheck).
    /// </summary>
    internal static List<(int Age, bool StatedAtEventTime, bool Uncertain)> FindAll(string text, IEnumerable<string> names, bool fullFormsOnly = false, Action? invalidAge = null)
    {
        var search = Search(names, fullFormsOnly);
        var found = new List<(int Age, bool StatedAtEventTime, bool Uncertain)>();
        foreach (var sentence in CjkText.Sentences(TextFolding.ForReading(text)))
            Read(sentence, search, found, invalidAge, store: null, reuse: null);
        return found;
    }

    /// <summary>
    /// <see cref="FindAll"/> next to any name form (with <paramref name="invalidAge"/>) and next to full name forms only, in
    /// one pass over the sentences: a name searched the same way in both (every CJK name) is matched once per sentence, and
    /// a Latin full form's whole-word search runs only in a sentence where its plain search matched.
    /// </summary>
    internal static (List<(int Age, bool StatedAtEventTime, bool Uncertain)> All, List<(int Age, bool StatedAtEventTime, bool Uncertain)> FullForms) FindBoth(
        string text, IReadOnlyList<string> names, Action? invalidAge = null)
    {
        var (any, full) = (Search(names, fullFormsOnly: false), Search(names, fullFormsOnly: true));
        var (all, fullForms) = (new List<(int, bool, bool)>(), new List<(int, bool, bool)>());
        var shared = new Dictionary<(string, bool), NameAges>();
        foreach (var sentence in CjkText.Sentences(TextFolding.ForReading(text)))
        {
            shared.Clear();
            Read(sentence, any, all, invalidAge, store: shared, reuse: null);
            Read(sentence, full, fullForms, invalidAge: null, store: null, reuse: shared);
        }
        return (all, fullForms);
    }

    private sealed record Matcher(string Name, bool AsWord, Lazy<Regex> After, Lazy<Regex> Before);

    private static (List<string> List, Matcher[] Matchers) Search(IEnumerable<string> names, bool fullFormsOnly)
    {
        // ponytail: the first 100 names only. Each name is a regex tried on every sentence that might hold it; a Profile of
        // thousands of aliases against a long article took minutes. Raise the cap if a real Profile needs more. Which forms
        // are searched then depends on their order, so such a Profile's ages never conclude (SearchesEveryName).
        // The names are searched in one form with the text: both through the reading fold (張文１ and 張文1, Ｃｈａｎｇ and Chang are one name).
        var list = names.Where(n => n.Length > 0 && (!fullFormsOnly || IsFullForm(n))).Take(MaxNames).Select(TextFolding.ForReading).ToList();
        var matchers = list.Select(n =>
        {
            var asWord = fullFormsOnly && !IsCjkName(n);
            return new Matcher(n, asWord, new(() => AgeAfterName(n, asWord), isThreadSafe: false), new(() => AgeBeforeName(n, asWord), isThreadSafe: false));
        }).ToArray();
        return (list, matchers);
    }

    // A name's ages in one sentence, and whether its patterns matched there at all (before the ages were judged).
    private sealed record NameAges(List<(int Age, bool StatedAtEventTime, bool Uncertain)> Ages, bool Matched);

    // One sentence's ages for one search. A name's ages are kept in store under the way it is searched; reuse holds what
    // another search of the sentence read: the same ages where the name is searched the same way, and where a name the
    // other search read without word bounds matched nothing, its whole-word search matches nothing either (every whole-word
    // match is a match without them). invalidAge is called only where the ages are read.
    private static void Read(string sentence, (List<string> List, Matcher[] Matchers) search, List<(int Age, bool StatedAtEventTime, bool Uncertain)> found,
        Action? invalidAge, Dictionary<(string, bool), NameAges>? store, Dictionary<(string, bool), NameAges>? reuse)
    {
        found.AddRange(AgesFromRespectivelyLists(sentence, search.List, invalidAge).Select(a => (a.Age, false, a.Uncertain)));
        if (!AgeMarker().IsMatch(sentence)) return;
        foreach (var m in search.Matchers)
        {
            if (!CanAppearIn(sentence, m.Name)) continue;
            if (reuse?.TryGetValue((m.Name, m.AsWord), out var known) == true)
            {
                found.AddRange(known.Ages);
                continue;
            }
            if (m.AsWord && reuse?.TryGetValue((m.Name, false), out var loose) == true && !loose.Matched) continue;
            var mine = new List<(int, bool, bool)>();
            var matched = false;
            // Two passes, so one mention between two ages (30歲的張文華（45歲）) gives both. The name starts the
            // name-then-age form and ends the age-then-name form; its other side is judged (IsWholeMention).
            foreach (Match match in m.After.Value.Matches(sentence))
                Add(match, !IsWholeOnLeft(sentence, match.Index));
            foreach (Match match in m.Before.Value.Matches(sentence))
                Add(match, !IsWholeOnRight(sentence, match.Index + match.Length));
            found.AddRange(mine);
            if (store is not null) store[(m.Name, m.AsWord)] = new(mine, matched);

            void Add(Match match, bool uncertain)
            {
                matched = true;
                if (TouchesOtherDigit(sentence, match.Groups["n"])) return;
                if (StatedAge(match) is var (age, atEvent)) mine.Add((age, atEvent, uncertain));
                else invalidAge?.Invoke();
            }
        }
    }

    /// <summary>
    /// Every name form is searched (at most <see cref="MaxNames"/>): only then may the ages read conclude, since which forms
    /// a longer Profile's search covers depends on their order.
    /// </summary>
    internal static bool SearchesEveryName(IEnumerable<string> names) => names.Count(n => n.Length > 0) <= MaxNames;

    /// <summary>
    /// The ASCII digit run <paramref name="n"/> touches a digit of any other script on either side
    /// (<see cref="TextCharacters.TouchesDecimalDigit"/>): 3٥, 3𝟝 are one mixed number, never an age, so its ASCII part is not
    /// read alone.
    /// </summary>
    internal static bool TouchesOtherDigit(string text, Group n) =>
        n.Success && n.Length > 0 && char.IsAsciiDigit(n.Value[0]) && TextCharacters.TouchesDecimalDigit(text, n.Index, n.Length);

    // Every form AgeNextToName matches holds one of these, so a sentence without any states no age.
    [GeneratedRegex("歲|岁|aged|year-old|years?\\s+old", RegexOptions.IgnoreCase)]
    private static partial Regex AgeMarker();

    // Every form holds the name, matched case-insensitively. A name of Chinese ideographs and uncased non-letters matches
    // only where it appears verbatim; any other name may match under case equivalences an ordinal search misses (İ, ß),
    // so it is always tried.
    private static bool CanAppearIn(string sentence, string name) =>
        !name.All(HasNoCaseEquivalent) || sentence.Contains(name, StringComparison.Ordinal);

    internal static bool HasNoCaseEquivalent(char c) =>
        CjkText.IsCjk(c) || (!char.IsLetter(c) && char.ToUpperInvariant(c) == c && char.ToLowerInvariant(c) == c);

    // The name, then its age: 張文華（45歲）, 張文華今年45歲, Chang Wen-Hua, aged 45, Chang Wen-Hua, 45 years old.
    private static Regex AgeAfterName(string name, bool asWord)
    {
        var n = NamePattern(name, asWord);
        return new Regex(
            $@"{n}\s?[（(，,]?\s?{GenderFirst}(?:今年|現年|(?<event>時年))?\s?{AgeNumber}{AgeUnit}|{n},?\s+aged\s+(?<n>{AsciiDigits})\b|{n},\s?(?<n>{AsciiDigits})\s+years?\s+old\b",
            RegexOptions.IgnoreCase);
    }

    // The age, then the name: 45歲的張文華, 時年45歲張文華, 45-year-old Chang Wen-Hua.
    private static Regex AgeBeforeName(string name, bool asWord)
    {
        var n = NamePattern(name, asWord);
        return new Regex($@"(?:(?<event>時年)\s?)?{NotThresholdOrApproximation}{AgeNumber}{AgeUnit}的?{n}|\b(?<n>{AsciiDigits})-year-old\s+{n}", RegexOptions.IgnoreCase);
    }

    private static string NamePattern(string name, bool asWord) => asWord ? $"{WordBefore}{Regex.Escape(name)}{WordAfter}" : Regex.Escape(name);

    /// <summary>
    /// The name at <paramref name="start"/> to <paramref name="end"/> is a whole mention: whole on both sides
    /// (<see cref="IsWholeOnLeft"/>, <see cref="IsWholeOnRight"/>). An age read next to a mention that is not whole may be
    /// another person's (歐陽張文華, 張文華明): uncertain.
    /// </summary>
    internal static bool IsWholeMention(string text, int start, int end) => IsWholeOnLeft(text, start) && IsWholeOnRight(text, end);

    /// <summary>
    /// Nothing continues the name after <paramref name="end"/>: the end, punctuation (not a name separator such as · or a
    /// hyphen: 張文華·阿里), whitespace or one of
    /// <see cref="SafeFollowers"/> (張文華宏, 張文華國小 and 張文華明 are other names). The next character is read whole (a
    /// supplementary-plane ideograph, 張文華𡘙, is one), and a private-use (造字) character is a name character too. Format
    /// characters and combining marks (a variation selector, U+200D) are skipped: the character after them decides.
    /// </summary>
    internal static bool IsWholeOnRight(string text, int end)
    {
        Rune next = default;
        while (end < text.Length)
        {
            Rune.DecodeFromUtf16(text.AsSpan(end), out next, out var used);
            if (!IsSkipped(next)) break;
            end += used;
        }
        if (end >= text.Length) return true;
        if (JoinsName(next)) return false;
        return !IsNameCharacter(next) || SafeFollowers.Any(f => text.AsSpan(end).StartsWith(f, StringComparison.Ordinal));
    }

    /// <summary>
    /// Nothing continues the name before <paramref name="start"/>, as <see cref="IsWholeOnRight"/> judges after it: the start,
    /// punctuation (not a name separator such as · or a hyphen: 阿里·張文華) or whitespace; a digit or Latin letter before a name
    /// that starts with an ideograph; a role word of the news
    /// digest (<see cref="NewsDigests.EndsWithRoleWord"/>: 被告張文華) or one of <see cref="SafePreceders"/> (與張文華). Any other
    /// character (歐陽張文華, an ideograph of a supplementary plane, a private-use character) may begin a longer name.
    /// </summary>
    internal static bool IsWholeOnLeft(string text, int start)
    {
        var before = text.AsSpan(0, start);
        Rune previous = default;
        while (!before.IsEmpty)
        {
            Rune.DecodeLastFromUtf16(before, out previous, out var used);
            if (!IsSkipped(previous)) break;
            before = before[..^used];
        }
        if (before.IsEmpty) return true;
        if (JoinsName(previous)) return false;
        if (!IsNameCharacter(previous)) return true;
        if (start < text.Length && CjkText.IsCjk(text[start]) && previous.IsAscii) return true;
        if (NewsDigests.EndsWithRoleWord(before)) return true;
        foreach (var p in SafePreceders)
            if (before.EndsWith(p, StringComparison.Ordinal)) return true;
        return false;
    }

    private static bool IsSkipped(Rune r) => Rune.GetUnicodeCategory(r) is UnicodeCategory.Format or UnicodeCategory.NonSpacingMark or UnicodeCategory.EnclosingMark;

    /// <summary>A name separator other than whitespace (阿里·張文華, as <see cref="NameComparison"/> splits names) or a hyphen continues the name.</summary>
    private static bool JoinsName(Rune r) =>
        r.IsBmp && ((TextCharacters.IsNameSeparator((char)r.Value) && !Rune.IsWhiteSpace(r)) || TextCharacters.IsNameHyphen(r));

    private static bool IsNameCharacter(Rune r) => Rune.IsLetterOrDigit(r) || Rune.GetUnicodeCategory(r) == UnicodeCategory.PrivateUse;

    /// <summary>
    /// Before a whole name: particles, verbs and lead-ins that are not part of a name there (與張文華, 據報張文華), and 主嫌. A
    /// closed, incomplete list, kept short: characters that are also surnames (和, 向, 由, 但) or end a given name (為: 王有為)
    /// are left out. A name after any
    /// other word is not whole, so its age is uncertain: an incomplete list costs a REVIEW, never a conclusion.
    /// </summary>
    internal static readonly string[] SafePreceders =
    [
        "據了解", "據報", "據悉", "主嫌", "偵辦", "審理", "搜索", "與", "及", "跟", "的", "是", "對", "將", "被", "把", "給", "稱", "指", "即", "而", "並", "且",
    ];

    /// <summary>
    /// After a whole name: particles that never start a name or an organisation (those the news digest reads after a name,
    /// <see cref="NewsDigests"/>, without 於, 在, 向, 將, 為, 以, 經, 曾, 都, 一, 有, 無, 和, 是, 今, 昨, 日, 前, 後, 對, 到, 把, 從, 指,
    /// 仍, 再, 又, 表, which can), and the offence and penalty words of a court text (被告張文華詐欺案件, 判處張文華有期徒刑). A closed,
    /// incomplete list: a name followed by any other word is not whole.
    /// </summary>
    internal static readonly string[] SafeFollowers =
    [
        "涉", "遭", "被", "與", "及", "等", "因", "已", "則", "也", "亦", "稱", "說", "並", "坦", "供", "否", "辯", "均", "獲", "未", "不", "的",
        "詐欺", "貪污", "違反", "侵占", "背信", "洗錢", "竊盜", "偽造", "有期徒刑", "無期徒刑", "拘役", "罰金", "死刑",
    ];

    // 時年 states the age at the reported event, not at the report date, after the name or before the age that precedes it.
    private static (int Age, bool StatedAtEventTime)? StatedAge(Match m) =>
        m.Success && Plausible(ChineseNumerals.Parse(m.Groups["n"].Value)) is { } age ? (age, m.Groups["event"].Success) : null;

    /// <summary>An age is read only from <see cref="MinAge"/> to <see cref="MaxAge"/>: 0, 200 or 999 next to a name is no age.</summary>
    private static int? Plausible(int? age) => age is >= MinAge and <= MaxAge ? age : null;

    internal const int MinAge = 1;
    internal const int MaxAge = 120;

    // "甲、乙分別為44歲、45歲": the names before 分別 pair up in order with the ages after it, in every such statement of the
    // sentence. The list must carry its unit (44、45歲); bare numbers are no ages. A participant is a list element that ends
    // with one of the names; its age is uncertain unless the name is whole on the left within the element (被告張文華,
    // 據報張文華; 歐陽張文華 may be another person).
    private static List<(int Age, bool Uncertain)> AgesFromRespectivelyLists(string sentence, IReadOnlyList<string> names, Action? invalidAge)
    {
        var all = new List<(int Age, bool Uncertain)>();
        for (var at = sentence.IndexOf(Respectively, StringComparison.Ordinal); at >= 0; at = sentence.IndexOf(Respectively, at + Respectively.Length, StringComparison.Ordinal))
            if (at > 0) all.AddRange(AgesFromRespectivelyList(sentence, at, names, invalidAge));
        return all;
    }

    private static List<(int Age, bool Uncertain)> AgesFromRespectivelyList(string sentence, int at, IReadOnlyList<string> names, Action? invalidAge)
    {
        var who = Regex.Match(sentence[..at], "[\\p{IsCJKUnifiedIdeographs}、和及與]+$").Value.Split('、', '和', '及', '與');
        var list = sentence[(at + Respectively.Length)..].TrimStart('為', ' ');
        var found = Regex.Matches(list, $"\\G{AgeNumber}(?:{AgeUnit})?\\s?[、，,和及]?\\s?");
        if (!found.Any(m => m.Value.Contains('歲', StringComparison.Ordinal) || m.Value.Contains('岁', StringComparison.Ordinal))) return [];
        if (found.Any(m => TouchesOtherDigit(list, m.Groups["n"]))) return [];
        var ages = found.Select(m => Plausible(ChineseNumerals.Parse(m.Groups["n"].Value))).ToList();
        if (ages.Count != who.Length) return [];
        // Whatever the order of the names: certain when any name the element ends with is whole there.
        var mine = Enumerable.Range(0, who.Length)
            .Select(i => (Index: i, Names: names.Where(n => who[i].EndsWith(n, StringComparison.Ordinal)).ToList()))
            .Where(x => x.Names.Count > 0).ToList();
        if (mine.Count == 0) return [];
        if (mine.Any(x => ages[x.Index] is null)) invalidAge?.Invoke();
        if (ages.Any(a => a is null)) return [];
        return [.. mine.Select(x => (ages[x.Index]!.Value, !x.Names.Any(n => IsWholeOnLeft(who[x.Index], who[x.Index].Length - n.Length))))];
    }
}

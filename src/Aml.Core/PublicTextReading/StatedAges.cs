using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using Aml.Core.PublicTextReading.Stages;
using Aml.Core.SharedKernel;
using Aml.Core.SharedKernel.Normalization;

namespace Aml.Core.PublicTextReading;

/// <summary>extraction-and-normalization.md#ages-in-source-text.</summary>
internal static partial class StatedAges
{
    // 40多歲 never matches, so approximate ages drop out. [0-9], not \d: extraction-and-normalization.md#text-cleaning.
    internal const string AsciiDigits = "(?<!\\d)[0-9]+(?!\\d)";
    private const string AgeNumber = $"(?<n>{AsciiDigits}|[〇零一二兩三四五六七八九十廿卅百]{{1,5}})";
    private const string AgeUnit = "\\s?(?:足|周|週)?[歲岁]";
    private const string NotThresholdOrApproximation = "(?<![\\d〇零一二兩三四五六七八九十廿卅百]|滿|約|逾|近|超過|未滿|年滿)";
    private const string Respectively = "分別";

    private const string GenderFirst = "(?:[男女][，,、]\\s?)?";

    private const int MaxNames = 100;

    /// <summary>Exactly one distinct certain age for the names; several, or only uncertain ones, give none.</summary>
    internal static int? FindStatedAge(string text, IEnumerable<string> names) =>
        FindAll(text, names).Where(a => !a.Uncertain).Select(a => a.Age).Distinct().ToList() is [var one] ? one : null;

    /// <summary>A form a stated value may conclude by: 文華 sits inside 張文華, so a CJK one needs three characters.</summary>
    internal static bool IsFullForm(string name) =>
        TextFolding.ForReading(name) is var n && (IsCjkName(n) ? n.Count(CjkText.IsCjk) >= MinFullCjkForm && !NativeNameForms.NamesNobody(n) : !NameComparison.HasMask(n));

    // CJK text has no word boundaries.
    private static bool IsCjkName(string name) => name.Any(CjkText.IsCjk);

    private const int MinFullCjkForm = 3;

    private const string WordBefore = @"(?<![\p{L}\p{M}\p{Nd}'’-])", WordAfter = @"(?![\p{L}\p{M}\p{Nd}'’-])";

    /// <summary>Uncertain: the name not whole on the side away from its age (25歲的張文華明, 張文華45歲 for 文華); it blocks as any
    /// age, but never concludes.</summary>
    internal static List<(int Age, bool StatedAtEventTime, bool Uncertain)> FindAll(string text, IEnumerable<string> names, bool fullFormsOnly = false, Action? invalidAge = null)
    {
        var search = Search(names, fullFormsOnly);
        var found = new List<(int Age, bool StatedAtEventTime, bool Uncertain)>();
        foreach (var sentence in CjkText.Sentences(TextFolding.ForReading(text)))
            Read(sentence, search, found, invalidAge, store: null, reuse: null);
        return found;
    }

    /// <summary>Any name form and full forms only in one pass: a name searched the same way in both is matched once per sentence.</summary>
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
        // ponytail: the first 100 names only, since each name is searched in every sentence (cost names × text length,
        // identity-adjudication.md#evidence-groups). Such a Profile's ages never conclude (SearchesEveryName).
        var list = names.Where(n => n.Length > 0 && (!fullFormsOnly || IsFullForm(n))).Take(MaxNames).Select(TextFolding.ForReading).ToList();
        var matchers = list.Select(n =>
        {
            var asWord = fullFormsOnly && !IsCjkName(n);
            return new Matcher(n, asWord, new(() => AgeAfterName(n, asWord), isThreadSafe: false), new(() => AgeBeforeName(n, asWord), isThreadSafe: false));
        }).ToArray();
        return (list, matchers);
    }

    private sealed record NameAges(List<(int Age, bool StatedAtEventTime, bool Uncertain)> Ages, bool Matched);

    // Where a name matched nothing without word bounds, its whole-word search matches nothing either.
    private static void Read(string sentence, (List<string> List, Matcher[] Matchers) search, List<(int Age, bool StatedAtEventTime, bool Uncertain)> found,
        Action? invalidAge, Dictionary<(string, bool), NameAges>? store, Dictionary<(string, bool), NameAges>? reuse)
    {
        found.AddRange(AgesFromRespectivelyLists(sentence, search.List, invalidAge).Select(a => (a.Age, false, a.Uncertain)));
        if (!AgeMarker().IsMatch(sentence)) return;
        foreach (var m in search.Matchers) ReadName(sentence, m, found, invalidAge, store, reuse);
    }

    private static void ReadName(string sentence, Matcher m, List<(int Age, bool StatedAtEventTime, bool Uncertain)> found, Action? invalidAge,
        Dictionary<(string, bool), NameAges>? store, Dictionary<(string, bool), NameAges>? reuse)
    {
        if (!CanAppearIn(sentence, m.Name)) return;
        if (reuse?.TryGetValue((m.Name, m.AsWord), out var known) == true)
        {
            found.AddRange(known.Ages);
            return;
        }
        if (m.AsWord && reuse?.TryGetValue((m.Name, false), out var loose) == true && !loose.Matched) return;
        var mine = new List<(int, bool, bool)>();
        // Two passes, so one mention between two ages (30歲的張文華（45歲）) gives both.
        var after = m.After.Value.Matches(sentence);
        foreach (Match match in after) AddAge(sentence, match, !IsWholeOnLeft(sentence, match.Index), mine, invalidAge);
        var before = m.Before.Value.Matches(sentence);
        foreach (Match match in before) AddAge(sentence, match, !IsWholeOnRight(sentence, match.Index + match.Length), mine, invalidAge);
        found.AddRange(mine);
        if (store is not null) store[(m.Name, m.AsWord)] = new(mine, after.Count + before.Count > 0);
    }

    private static void AddAge(string sentence, Match match, bool uncertain, List<(int, bool, bool)> mine, Action? invalidAge)
    {
        if (TouchesOtherDigit(sentence, match.Groups["n"])) return;
        if (StatedAge(match) is var (age, atEvent)) mine.Add((age, atEvent, uncertain));
        else invalidAge?.Invoke();
    }

    /// <summary>Only then may the ages conclude: which forms a longer Profile's search covers depends on their order.</summary>
    internal static bool SearchesEveryName(IEnumerable<string> names) => names.Count(n => n.Length > 0) <= MaxNames;

    internal static bool TouchesOtherDigit(string text, Group n) =>
        n.Success && n.Length > 0 && char.IsAsciiDigit(n.Value[0]) && TextCharacters.TouchesDecimalDigit(text, n.Index, n.Length);

    // Every age form holds one of these, so a sentence without any states no age.
    [GeneratedRegex("歲|岁|aged|year-old|years?\\s+old", RegexOptions.IgnoreCase)]
    private static partial Regex AgeMarker();

    // Any name but ideographs and uncased characters may match under case equivalences an ordinal search misses (İ, ß).
    private static bool CanAppearIn(string sentence, string name) =>
        !name.All(HasNoCaseEquivalent) || sentence.Contains(name, StringComparison.Ordinal);

    internal static bool HasNoCaseEquivalent(char c) =>
        CjkText.IsCjk(c) || (!char.IsLetter(c) && char.ToUpperInvariant(c) == c && char.ToLowerInvariant(c) == c);

    private static Regex AgeAfterName(string name, bool asWord)
    {
        var n = NamePattern(name, asWord);
        return new Regex(
            $@"{n}\s?[（(，,]?\s?{GenderFirst}(?:今年|現年|(?<event>時年))?\s?{AgeNumber}{AgeUnit}|{n},?\s+aged\s+(?<n>{AsciiDigits})\b|{n},\s?(?<n>{AsciiDigits})\s+years?\s+old\b",
            RegexOptions.IgnoreCase);
    }

    private static Regex AgeBeforeName(string name, bool asWord)
    {
        var n = NamePattern(name, asWord);
        return new Regex($@"(?:(?<event>時年)\s?)?{NotThresholdOrApproximation}{AgeNumber}{AgeUnit}的?{n}|\b(?<n>{AsciiDigits})-year-old\s+{n}", RegexOptions.IgnoreCase);
    }

    private static string NamePattern(string name, bool asWord) => asWord ? $"{WordBefore}{Regex.Escape(name)}{WordAfter}" : Regex.Escape(name);

    internal static bool IsWholeMention(string text, int start, int end) => IsWholeOnLeft(text, start) && IsWholeOnRight(text, end);

    /// <summary>A private-use (造字) character continues a name; format characters and combining marks are skipped.</summary>
    internal static bool IsWholeOnRight(string text, int end)
    {
        Rune next = default;
        var used = 0;
        while (end < text.Length && IsSkippedFirst(text.AsSpan(end), out next, out used)) end += used;
        if (end >= text.Length) return true;
        if (JoinsName(next)) return false;
        return !IsNameCharacter(next) || SafeFollowers.Any(f => text.AsSpan(end).StartsWith(f, StringComparison.Ordinal));
    }

    /// <summary>As <see cref="IsWholeOnRight"/>; a role word of the news digest (被告張文華) also ends what comes before.</summary>
    internal static bool IsWholeOnLeft(string text, int start)
    {
        var before = text.AsSpan(0, start);
        Rune previous = default;
        var used = 0;
        while (!before.IsEmpty && IsSkippedLast(before, out previous, out used)) before = before[..^used];
        if (before.IsEmpty) return true;
        if (JoinsName(previous)) return false;
        if (!IsNameCharacter(previous)) return true;
        if (start < text.Length && CjkText.IsCjk(text[start]) && previous.IsAscii) return true;
        return NewsDigests.EndsWithRoleWord(before) || StageText.EndsWithAny(before, SafePreceders);
    }

    private static bool IsSkippedFirst(ReadOnlySpan<char> text, out Rune first, out int used)
    {
        Rune.DecodeFromUtf16(text, out first, out used);
        return IsSkipped(first);
    }

    private static bool IsSkippedLast(ReadOnlySpan<char> text, out Rune last, out int used)
    {
        Rune.DecodeLastFromUtf16(text, out last, out used);
        return IsSkipped(last);
    }

    private static bool IsSkipped(Rune r) => Rune.GetUnicodeCategory(r) is UnicodeCategory.Format or UnicodeCategory.NonSpacingMark or UnicodeCategory.EnclosingMark;

    // 阿里·張文華: a name separator other than white space, or a hyphen, continues the name.
    private static bool JoinsName(Rune r) =>
        r.IsBmp && ((TextCharacters.IsNameSeparator((char)r.Value) && !Rune.IsWhiteSpace(r)) || TextCharacters.IsNameHyphen(r));

    private static bool IsNameCharacter(Rune r) => Rune.IsLetterOrDigit(r) || Rune.GetUnicodeCategory(r) == UnicodeCategory.PrivateUse;

    /// <summary>Surnames (和, 向) and given-name ends (為) left out; incomplete costs a REVIEW, never a conclusion.</summary>
    internal static readonly string[] SafePreceders =
    [
        "據了解", "據報", "據悉", "主嫌", "偵辦", "審理", "搜索", "與", "及", "跟", "的", "是", "對", "將", "被", "把", "給", "稱", "指", "即", "而", "並", "且",
    ];

    /// <summary>Particles that never start a name or an organisation, and a court text's offence and penalty words; closed.</summary>
    internal static readonly string[] SafeFollowers =
    [
        "涉", "遭", "被", "與", "及", "等", "因", "已", "則", "也", "亦", "稱", "說", "並", "坦", "供", "否", "辯", "均", "獲", "未", "不", "的",
        "詐欺", "貪污", "違反", "侵占", "背信", "洗錢", "竊盜", "偽造", "有期徒刑", "無期徒刑", "拘役", "罰金", "死刑",
    ];

    // 時年 states the age at the reported event, not at the report date.
    private static (int Age, bool StatedAtEventTime)? StatedAge(Match m) =>
        m.Success && Plausible(ChineseNumerals.Parse(m.Groups["n"].Value)) is { } age ? (age, m.Groups["event"].Success) : null;

    private static int? Plausible(int? age) => age is >= MinAge and <= MaxAge ? age : null;

    internal const int MinAge = 1;
    internal const int MaxAge = 120;

    // 甲、乙分別為44歲、45歲: the names before 分別 pair up in order with the ages after it; bare numbers are no ages.
    private static List<(int Age, bool Uncertain)> AgesFromRespectivelyLists(string sentence, IReadOnlyList<string> names, Action? invalidAge)
    {
        var all = new List<(int Age, bool Uncertain)>();
        for (var at = sentence.IndexOf(Respectively, StringComparison.Ordinal); at >= 0; at = sentence.IndexOf(Respectively, at + Respectively.Length, StringComparison.Ordinal))
            all.AddRange(AgesFromRespectivelyList(sentence, at, names, invalidAge));
        return all;
    }

    private static List<(int Age, bool Uncertain)> AgesFromRespectivelyList(string sentence, int at, IReadOnlyList<string> names, Action? invalidAge)
    {
        if (at == 0) return []; // nothing before 分別 names anyone
        var who = Regex.Match(sentence[..at], "[\\p{IsCJKUnifiedIdeographs}、和及與]+$").Value.Split('、', '和', '及', '與');
        var list = sentence[(at + Respectively.Length)..].TrimStart('為', ' ');
        var found = Regex.Matches(list, $"\\G{AgeNumber}(?:{AgeUnit})?\\s?[、，,和及]?\\s?");
        if (!found.Any(m => m.Value.Contains('歲', StringComparison.Ordinal) || m.Value.Contains('岁', StringComparison.Ordinal))) return [];
        if (found.Any(m => TouchesOtherDigit(list, m.Groups["n"]))) return [];
        var ages = found.Select(m => Plausible(ChineseNumerals.Parse(m.Groups["n"].Value))).ToList();
        if (ages.Count != who.Length) return [];
        var mine = Enumerable.Range(0, who.Length)
            .Select(i => (Index: i, Names: names.Where(n => who[i].EndsWith(n, StringComparison.Ordinal)).ToList()))
            .Where(x => x.Names.Count > 0).ToList();
        if (mine.Count == 0) return [];
        if (mine.Any(x => ages[x.Index] is null)) invalidAge?.Invoke();
        if (ages.Any(a => a is null)) return [];
        return [.. mine.Select(x => (ages[x.Index]!.Value, !x.Names.Any(n => IsWholeOnLeft(who[x.Index], who[x.Index].Length - n.Length))))];
    }
}

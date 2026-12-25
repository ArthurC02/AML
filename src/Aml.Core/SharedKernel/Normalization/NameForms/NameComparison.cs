using System.Buffers;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.RegularExpressions;
using Aml.Core.SharedKernel.TextCleaning;

namespace Aml.Core.SharedKernel.Normalization.NameForms;

/// <summary>A struct's static rule, so the word scan calls it directly per character.</summary>
internal interface IWordSeparator
{
    static abstract bool IsSeparator(char c);
}

public static partial class NameComparison
{
    public const string DiacriticVariant = "DIACRITIC_VARIANT";
    public const string NameOrderVariant = "NAME_ORDER_VARIANT";
    public const string NotComparableCrossScript = SharedKernel.EvidenceDetails.NotComparableCrossScript;

    /// <summary>A key holding it is never EXACT.</summary>
    public const char UnknownCharacter = '?';

    /// <summary>The one validity check of a name field; numbered romanisation such as Ou1Yang2 is a name, A123456789 is not.</summary>
    public static bool IsName(string? value)
    {
        if (string.IsNullOrWhiteSpace(value) || SourceValues.IsPlaceholder(value)) return false;
        var n = TextFolding.Nfkc(value).Trim();
        var bare = new string([.. n.Where(c => !char.IsWhiteSpace(c) && c is not ('-' or '/' or '.'))]);
        if (bare.Length == 0 || bare.All(char.IsDigit)) return false;
        return !DocumentNumberForm().IsMatch(n.Replace("-", "", StringComparison.Ordinal));
    }

    [GeneratedRegex(@"^[A-Za-z]{1,2}[0-9]{6,}(?:[A-Za-z]|\([A-Za-z0-9]\))?$")]
    private static partial Regex DocumentNumberForm();

    /// <summary>Private-use (造字) characters are kept; unrenderable ones become <see cref="UnknownCharacter"/>.</summary>
    public static string NameKey(string name, bool foldVariants = false) => Key(name, new(Order: false, Strip: true, Fold: foldVariants), masks: false);

    private const int MaxStackallocChars = 512;

    /// <param name="masks">The equality test reads masks as unknown characters; retrieval keys (NameKey, NameKeys) drop a
    /// mask symbol and keep a letter mask as a letter.</param>
    private static string Key(string name, Relaxation x, bool masks)
    {
        var (fold, keepDiacritics) = (x.Fold, !x.Strip);
        var d = TextFolding.Nfkc(name);
        // Masks are read on the characters as written, before a fold could turn Ô beside an ideograph into the mask letter O.
        if (masks) d = MarkMasks(d);
        if (!keepDiacritics && !TextFolding.IsNormalizationInvariant(d)) d = FoldDiacritics(d);
        // Each rune (one or two chars) becomes at most one rune of at most two chars: twice the length always fits.
        var capacity = d.Length * 2;
        char[]? rented = null;
        var key = capacity <= MaxStackallocChars ? stackalloc char[capacity] : (rented = ArrayPool<char>.Shared.Rent(capacity));
        var length = 0;
        for (var i = 0; i < d.Length;)
        {
            Rune.DecodeFromUtf16(d.AsSpan(i), out var r, out var used);
            var k = KeyRune(r, fold, keepDiacritics);
            length += k.Value == 0 ? 0 : k.EncodeToUtf16(key[length..]);
            i += used;
        }
        var result = new string(key[..length]);
        // No finally: a buffer an exception leaves unreturned is only collected, and a try around the loop would nest it.
        if (rented is not null) ArrayPool<char>.Shared.Return(rented);
        return result;
    }

    // An unrenderable rune is unknown, a rune outside the key is dropped (U+0000, never a key character), a key rune
    // upper-cased or folded.
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static Rune KeyRune(Rune r, bool fold, bool keepDiacritics)
    {
        if (TextCharacters.IsUnrenderable(r)) return new Rune(UnknownCharacter);
        if (!IsKeyCharacter(r, keepDiacritics)) return default;
        return fold && CjkVariants.TryGetValue(r.Value, out var v) ? new Rune(v) : Rune.ToUpperInvariant(r);
    }

    private static string MarkMasks(string d)
    {
        var marked = new StringBuilder(d.Length);
        for (var i = 0; i < d.Length;)
        {
            Rune.DecodeFromUtf16(d.AsSpan(i), out var r, out var used);
            AppendMarked(marked, d, i, used, IsMask(r) || IsLetterMaskBetweenIdeographs(d, i));
            i += used;
        }
        return marked.ToString();
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static void AppendMarked(StringBuilder marked, string d, int at, int used, bool masked)
    {
        if (masked) marked.Append(UnknownCharacter);
        else marked.Append(d, at, used);
    }

    // đ has no canonical decomposition. A kana voicing mark (ゴ is コ + U+3099, パ is ハ + U+309A) is no accent: it makes
    // another sound, so the kana is composed again and keeps it.
    private static string FoldDiacritics(string s) =>
        KanaWithVoicingMark().Replace(TextFolding.Nfd(s.Replace('đ', 'd').Replace('Đ', 'D')), m => TextFolding.Nfc(m.Value));

    // Kana and the iteration marks ゝ ヽ (ゞ is ゝ + U+3099, ヾ is ヽ + U+3099).
    [GeneratedRegex("[ぁ-ゖゝァ-ヺヽ][゙゚]")]
    private static partial Regex KanaWithVoicingMark();

    private static bool IsMask(Rune r) => r.IsBmp && TextCharacters.IsMaskSymbol((char)r.Value);

    /// <summary>張O華 or 陳XX is masked; 王大明Oscar or 張文華Xu is a Latin word beside the characters.</summary>
    private static bool IsLetterMaskBetweenIdeographs(string s, int at)
    {
        if (!TextCharacters.IsLetterMask(s[at])) return false;
        var before = at - 1;
        while (before >= 0 && TextCharacters.IsLetterMask(s[before])) before--;
        var after = at + 1;
        while (after < s.Length && TextCharacters.IsLetterMask(s[after])) after++;
        var (cjkBefore, cjkAfter) = (before >= 0 && IsIdeographOrMaskAt(s, before, backward: true), after < s.Length && IsIdeographOrMaskAt(s, after, backward: false));
        var (latinBefore, latinAfter) = (before >= 0 && IsLatinLetter(s[before]), after < s.Length && IsLatinLetter(s[after]));
        return (cjkBefore && !latinAfter) || (cjkAfter && !latinBefore);
    }

    // Basic Latin to Latin Extended-B, and Latin Extended Additional.
    private static bool IsLatinLetter(char c) => char.IsLetter(c) && (c < 'ɐ' || c is >= 'Ḁ' and <= 'ỿ');

    private static bool IsIdeographOrMaskAt(string s, int at, bool backward)
    {
        var start = backward && at > 0 && char.IsLowSurrogate(s[at]) && char.IsHighSurrogate(s[at - 1]) ? at - 1 : at;
        Rune.DecodeFromUtf16(s.AsSpan(start), out var r, out _);
        return TextCharacters.IsCjkOrSupplementaryIdeograph(r) || TextCharacters.IsUnrenderable(r) || IsMask(r);
    }

    // The one mark whose upper case is a letter: kept, it would equal a name written with that letter.
    private const int CombiningIotaSubscript = 0x0345;

    private static bool IsKeyCharacter(Rune r, bool keepDiacritics) =>
        Rune.IsLetterOrDigit(r) || Rune.GetUnicodeCategory(r) == UnicodeCategory.PrivateUse
        || (keepDiacritics && r.Value != CombiningIotaSubscript && Rune.GetUnicodeCategory(r) == UnicodeCategory.NonSpacingMark);

    internal static string[] NameTokens(string name) => [.. Words<NameSeparator>(TextFolding.Nfkc(name))];

    private readonly struct NameSeparator : IWordSeparator
    {
        public static bool IsSeparator(char c) => TextCharacters.IsNameSeparator(c);
    }

    /// <summary>The runs of <paramref name="text"/> between separators, none empty.</summary>
    internal static List<string> Words<TSeparator>(string text) where TSeparator : struct, IWordSeparator
    {
        var words = new List<string>();
        var start = WordStart<TSeparator>(text, 0);
        while (start < text.Length)
        {
            var end = WordEnd<TSeparator>(text, start);
            words.Add(text[start..end]);
            start = WordStart<TSeparator>(text, end);
        }
        return words;
    }

    private static int WordStart<TSeparator>(string text, int from) where TSeparator : struct, IWordSeparator
    {
        while (from < text.Length && TSeparator.IsSeparator(text[from])) from++;
        return from;
    }

    private static int WordEnd<TSeparator>(string text, int from) where TSeparator : struct, IWordSeparator
    {
        while (from < text.Length && !TSeparator.IsSeparator(text[from])) from++;
        return from;
    }

    public static IEnumerable<string> NameKeys(string name, bool foldVariants = false) => Keys(name, new(Order: true, Strip: true, Fold: foldVariants), masks: false);

    /// <summary>Two names share one exactly when <see cref="CompareNames"/> finds them EXACT; a masked name has none.</summary>
    public static IEnumerable<string> ExactKeys(string name) =>
        Keys(name, new(Order: true, Strip: true, Fold: true), masks: true).Where(k => k.Length > 0 && !k.Contains(UnknownCharacter, StringComparison.Ordinal));

    private static IEnumerable<string> Keys(string name, Relaxation x, bool masks)
    {
        yield return Key(name, x, masks);
        var tokens = NameTokens(name);
        if (!x.Order || tokens.Length < 2) yield break;
        yield return Key(string.Join(' ', tokens[1..]) + " " + tokens[0], x, masks);
        yield return Key(tokens[^1] + " " + string.Join(' ', tokens[..^1]), x, masks);
    }

    private readonly record struct Relaxation(bool Order, bool Strip, bool Fold)
    {
        public string? Detail => Fold || Strip || Order
            ? EvidenceDetails.Joined(new[] { Fold ? Findings.VariantCharacters : null, Strip ? DiacriticVariant : null, Order ? NameOrderVariant : null }.OfType<string>())
            : null;
    }

    private static readonly Relaxation[] RelaxationsFewestFirst =
        [new(false, false, false), new(true, false, false), new(false, true, false), new(false, false, true),
         new(true, true, false), new(true, false, true), new(false, true, true), new(true, true, true)];

    /// <summary>docs/feature/identity-adjudication.md#name-comparison. Similarity only grades PARTIAL; it is never support.</summary>
    public static (ComparisonStatus Status, string? Detail) CompareNames(IEnumerable<string> subject, IEnumerable<string> profile)
    {
        var s = subject.Where(IsName).ToList();
        var p = profile.Where(IsName).ToList();
        if (s.Count == 0) return (ComparisonStatus.SubjectMissing, null);
        if (p.Count == 0) return (ComparisonStatus.ProfileMissing, null);
        if (IsExact(s, p, out var relaxations)) return (ComparisonStatus.Exact, relaxations);
        if (s.Where(n => !HasMask(n)).Any(a => p.Where(n => !HasMask(n)).Any(b => Romanization.SameReading(a, b))))
            return (ComparisonStatus.Partial, Findings.RomanizationVariant);
        return (ComparisonStatus.Partial, SimilarityDetail(s, p));
    }

    internal static bool HasMask(string name) =>
        Key(name, new(Order: false, Strip: false, Fold: false), masks: true).Contains(UnknownCharacter, StringComparison.Ordinal);

    private static bool IsExact(List<string> s, List<string> p, out string? relaxationsUsed)
    {
        var used = 0;
        while (used < RelaxationsFewestFirst.Length && !ShareAKey(s, p, RelaxationsFewestFirst[used])) used++;
        var exact = used < RelaxationsFewestFirst.Length;
        relaxationsUsed = exact ? RelaxationsFewestFirst[used].Detail : null;
        return exact;
    }

    private static bool ShareAKey(List<string> s, List<string> p, Relaxation x) => Comparable(s, x).Intersect(Comparable(p, x)).Any();

    private static IEnumerable<string> Comparable(List<string> names, Relaxation x) =>
        names.SelectMany(n => Keys(n, x, masks: true)).Where(k => k.Length > 0 && !k.Contains(UnknownCharacter, StringComparison.Ordinal));

    public static int? LowestEditDistance(IEnumerable<string> subject, IEnumerable<string> profile) =>
        ComparablePairs([.. subject.Where(IsName)], [.. profile.Where(IsName)]) is { Count: > 0 } pairs ? pairs.Min(x => Similarity.Levenshtein(x.a, x.b)) : null;

    private static List<(string a, string b, bool Cjk)> ComparablePairs(List<string> s, List<string> p) =>
        (from a in s.SelectMany(n => NameKeys(n, true))
         from b in p.SelectMany(n => NameKeys(n, true))
         let script = SharedScript(a, b)
         where script is not null
         select (a, b, script == Script.Cjk)).ToList();

    private static string SimilarityDetail(List<string> s, List<string> p)
    {
        var pairs = ComparablePairs(s, p);
        if (pairs.Count == 0) return NotComparableCrossScript;
        var best = pairs.MaxBy(x => Similarity.JaroWinkler(x.a, x.b));
        var jw = Similarity.JaroWinkler(best.a, best.b);
        var lev = pairs.Min(x => Similarity.Levenshtein(x.a, x.b));
        var threshold = best.Cjk ? NameSimilarityThresholdCjk : NameSimilarityThresholdLatin;
        return EvidenceDetails.NameNotIdentical(jw, lev, jw >= threshold ? "SIMILAR" : "DISSIMILAR");
    }

    // ponytail: placeholder thresholds, one per script, pending calibration from labelled cases (open question); they only
    // label the PARTIAL detail and never make the name support, a conflict or a hit.
    public const double NameSimilarityThresholdCjk = 0.90;
    public const double NameSimilarityThresholdLatin = 0.90;

    [Flags]
    private enum Script { None = 0, Latin = 1, Cjk = 2, Other = 4 }

    private static Script? SharedScript(string a, string b)
    {
        var both = Scripts(a) & Scripts(b);
        return both.HasFlag(Script.Cjk) ? Script.Cjk : both.HasFlag(Script.Latin) ? Script.Latin : both.HasFlag(Script.Other) ? Script.Other : null;
    }

    private const int LatinExtendedBEnd = 0x024F;
    private const int LatinExtendedAdditionalStart = 0x1E00;
    private const int LatinExtendedAdditionalEnd = 0x1EFF;
    private const int CjkRadicalsSupplementStart = 0x2E80;

    private static Script Scripts(string key)
    {
        var s = Script.None;
        foreach (var r in key.EnumerateRunes())
            s |= Rune.GetUnicodeCategory(r) == UnicodeCategory.PrivateUse ? Script.Cjk
                : !Rune.IsLetter(r) ? Script.None
                : r.Value <= LatinExtendedBEnd || r.Value is >= LatinExtendedAdditionalStart and <= LatinExtendedAdditionalEnd ? Script.Latin
                : r.Value >= CjkRadicalsSupplementStart ? Script.Cjk
                : Script.Other;
        return s;
    }

    private const string DistinctSurnamesNeverFolded = "涂塗云雲余餘后後";

    // ponytail: the controlled list holds same-reading variants seen in name data (鍾/鐘) and simplified forms that OpenCC
    // maps one-to-many; it needs business approval and grows from reviewed cases.
    private static readonly Dictionary<char, char> ControlledVariants = new()
    {
        ['鍾'] = '鐘',
        ['钟'] = '鐘',
        ['声'] = '聲',
        ['陈'] = '陳',
        ['张'] = '張',
        ['刘'] = '劉',
        ['杨'] = '楊',
        ['黄'] = '黃',
        ['吴'] = '吳',
        ['赵'] = '趙',
        ['郑'] = '鄭',
        ['许'] = '許',
        ['邓'] = '鄧',
        ['冯'] = '馮',
        ['韩'] = '韓',
        ['萧'] = '蕭',
        ['叶'] = '葉',
        ['苏'] = '蘇',
        ['卢'] = '盧',
        ['罗'] = '羅',
        ['谢'] = '謝',
        ['钱'] = '錢',
        ['孙'] = '孫',
        ['马'] = '馬',
        ['龙'] = '龍',
        ['东'] = '東',
        ['国'] = '國',
        ['华'] = '華',
        ['伟'] = '偉',
        ['丽'] = '麗',
        ['庄'] = '莊',
        ['荣'] = '榮',
        ['宁'] = '寧',
        ['台'] = '臺',
        ['阳'] = '陽',
        ['贵'] = '貴',
        ['宝'] = '寶',
        ['凤'] = '鳳',
        ['兰'] = '蘭',
        ['颖'] = '穎',
        // Old, Kangxi or Hong Kong forms fold to the Taiwan standard form. Kept apart on purpose, as distinct name
        // characters: 哲/喆, 梁/樑, 凌/淩, 岡/崗, 著/着, 妝/粧, and 涂/塗 (DistinctSurnamesNeverFolded).
        ['杰'] = '傑',
        ['啓'] = '啟',
        ['启'] = '啟',
        ['衆'] = '眾',
        ['众'] = '眾',
        ['凃'] = '涂',
        ['眞'] = '真',
        ['衞'] = '衛',
        ['靑'] = '青',
        ['淸'] = '清',
        ['爲'] = '為',
        ['髙'] = '高',
        ['寳'] = '寶',
        ['栢'] = '柏',
        ['姸'] = '妍',
        ['嫺'] = '嫻',
        ['敍'] = '敘',
        ['珎'] = '珍',
        ['裡'] = '裏',
        ['麪'] = '麵',
        ['滙'] = '匯',
        ['産'] = '產',
        ['敎'] = '教',
        ['綫'] = '線',
        ['玅'] = '妙',
        ['栁'] = '柳',
        ['勛'] = '勳',
        ['堃'] = '坤',
        ['广'] = '廣',
        ['万'] = '萬',
        ['党'] = '黨',
        ['须'] = '須',
    };

    // OpenCC one-to-one (Data/hans-hant.txt) overridden by the controlled list; the distinct surnames leave OpenCC's table
    // first, and a character OpenCC maps to a controlled variant (启 → 啓) follows it on to the target (啟).
    private static readonly Dictionary<int, int> CjkVariants = BuildVariants();

    private static Dictionary<int, int> BuildVariants()
    {
        var map = EmbeddedTables.Lines("hans-hant.txt").Select(l => l.EnumerateRunes().ToArray()).ToDictionary(r => r[0].Value, r => r[1].Value);
        foreach (var k in map.Where(x => DistinctSurnamesNeverFolded.Any(c => x.Key == c || x.Value == c)).Select(x => x.Key).ToList()) map.Remove(k);
        foreach (var (k, v) in ControlledVariants) map[k] = v;
        foreach (var k in map.Keys.ToList()) map[k] = ThroughControlledVariant(map[k]);
        return map;
    }

    private static int ThroughControlledVariant(int target) =>
        target <= char.MaxValue && ControlledVariants.TryGetValue((char)target, out var next) ? next : target;
}

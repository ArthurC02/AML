using System.Collections.Frozen;
using System.Text;
using Aml.Core.Shared;

namespace Aml.Core.Normalization;

/// <summary>A search variant only: never converted back to Chinese and never a new source name.</summary>
public static class Romanization
{
    private const int MinSyllables = 2;
    private const int LongestSyllable = 6;

    public static bool SameReading(string a, string b)
    {
        var x = SyllableReadingsPerWordOrder(a);
        var y = SyllableReadingsPerWordOrder(b);
        if (x is null || y is null) return false;
        var sourceOrder = y[0];
        if (sourceOrder.Length < MinSyllables) return false;
        return x.Any(o => o.Length == sourceOrder.Length && o.Zip(sourceOrder).All(t => t.First.Set.Overlaps(t.Second.Set)));
    }

    /// <summary>Hanyu Pinyin keys (ü as V) for retrieval across scripts; capped per word order so every word order is kept.</summary>
    public static IReadOnlyList<string> ReadingKeys(string name)
    {
        var n = TextFolding.Nfkc(name);
        if (HasHanzi(n)) return HanziReadingKeys(n);
        return SyllableReadingsPerWordOrder(name)?.SelectMany(o => Product(Array.ConvertAll(o, r => r.InOrder)).Take(MaxReadingKeys)).Distinct().ToList() ?? [];
    }

    // ponytail: a fixed cap keeps the index small; a name past it may miss a reading match (identity-adjudication.md#retrieval-modes).
    // Three syllables of four readings each (4 × 4 × 4) fit whole.
    public const int MaxReadingKeys = 64;

    private static bool HasHanzi(string name)
    {
        if (Ascii.IsValid(name)) return false;
        foreach (var r in name.EnumerateRunes())
            if (HanziReadings.ContainsKey(r.Value)) return true;
        return false;
    }

    private static List<string> HanziReadingKeys(string name)
    {
        var sets = new List<string[]>();
        foreach (var r in name.EnumerateRunes())
            if (HanziReadings.TryGetValue(r.Value, out var p)) sets.Add(p);
            else if (IsUnreadUnknownOrOtherScript(r)) return [];
        return Product(sets).Take(MaxReadingKeys).ToList();
    }

    private static bool IsUnreadUnknownOrOtherScript(Rune r) =>
        TextCharacters.IsUnrenderable(r) || (!Rune.IsWhiteSpace(r) && !Rune.IsPunctuation(r));

    private static IEnumerable<string> Product(IReadOnlyList<string[]> options)
    {
        if (options.Any(o => o.Length == 0)) yield break;
        var pick = new int[options.Count];
        var parts = new string[options.Count];
        while (true)
        {
            for (var i = 0; i < options.Count; i++) parts[i] = options[i][pick[i]];
            yield return string.Concat(parts);
            var last = options.Count - 1;
            while (last >= 0 && ++pick[last] == options[last].Length) pick[last--] = 0;
            if (last < 0) yield break;
        }
    }

    private static List<SyllableReadings[]>? SyllableReadingsPerWordOrder(string name)
    {
        var words = NameComparison.NameTokens(name).SelectMany(w => w.Split([',', '.'], StringSplitOptions.RemoveEmptyEntries)).ToArray();
        if (words.Length == 0) return null;
        // ponytail: a hyphen marks Taiwanese passport style (Chi-Hung is ji/qi, not chi); a name-level system detector is
        // the upgrade if reviewed cases show misses.
        var taiwanStyle = words.Any(w => w.Contains('-', StringComparison.Ordinal));
        var readingsPerWord = new List<SyllableReadings[]>();
        foreach (var w in words)
            if (Syllables(w) is { } s) readingsPerWord.Add(Array.ConvertAll(s, x => taiwanStyle ? ReadingsOf[x].TaiwanStyle : ReadingsOf[x].Pinyin));
            else return null;
        return WordOrders(readingsPerWord).Select(o => o.SelectMany(x => x).ToArray()).ToList();
    }

    private static IEnumerable<List<T[]>> WordOrders<T>(List<T[]> w)
    {
        yield return w;
        if (w.Count < 2) yield break;
        yield return [.. w[1..], w[0]];
        if (w.Count > 2) yield return [w[^1], .. w[..^1]];
    }

    private static string[]? Syllables(string word)
    {
        var acc = new List<string>();
        foreach (var hyphenPart in word.Split('-', StringSplitOptions.RemoveEmptyEntries))
        {
            var key = NameComparison.NameKey(hyphenPart);
            if (key.Length is 0 or > MaxWordLetters || !key.All(char.IsAsciiLetter) || !Split(key, 0, acc, new bool[key.Length])) return null;
        }
        return acc.Count == 0 ? null : [.. acc];
    }

    /// <summary>A longer word is no romanized Chinese name, and the split recurses once per syllable.</summary>
    public const int MaxWordLetters = 48;

    // ponytail: longest syllable first (XIAN, not XI'AN). A failed position is not retried, so the split is linear.
    private static bool Split(string s, int i, List<string> acc, bool[] failed)
    {
        if (i == s.Length) return true;
        if (failed[i]) return false;
        for (var n = Math.Min(LongestSyllable, s.Length - i); n > 0; n--)
        {
            var candidate = s.AsSpan(i, n);
            if (!PinyinBySpan.TryGetValue(candidate, out var syllable) && !SpellingsBySpan.TryGetValue(candidate, out syllable, out _)) continue;
            acc.Add(syllable);
            if (Split(s, i + n, acc, failed)) return true;
            acc.RemoveAt(acc.Count - 1);
        }
        failed[i] = true;
        return false;
    }

    private sealed record SyllableReadings(HashSet<string> Set, string[] InOrder)
    {
        public static SyllableReadings Of(HashSet<string> set) => new(set, [.. set]);
    }

    private static HashSet<string> Readings(string syllable, bool taiwanStyle)
    {
        var isPinyin = Pinyin.Contains(syllable);
        if (!Spellings.TryGetValue(syllable, out var other)) return isPinyin ? [syllable] : [];
        return isPinyin && !taiwanStyle ? [.. other, syllable] : other;
    }

    private const int PinyinColumn = 0;
    private const int WadeGilesPassportColumn = 1;
    private const int TongyongColumn = 2;

    private static readonly string[][] Rows = EmbeddedTables.Lines("romanization.txt").Select(l => l.Split('\t')).ToArray();
    private static readonly HashSet<string> Pinyin = Rows.Select(r => r[PinyinColumn]).ToHashSet();

    // ponytail: the passport list is controlled and grows from reviewed cases.
    private static readonly (string Spelling, string Pinyin)[] PassportSpellings = [("LEE", "LI"), ("JENN", "REN"), ("JONG", "ZHONG"), ("SOONG", "SONG")];

    private static readonly Dictionary<string, HashSet<string>> Spellings = Rows
        .SelectMany(r => new[] { (r[WadeGilesPassportColumn], r[PinyinColumn]), (r[TongyongColumn], r[PinyinColumn]) })
        .Concat(PassportSpellings)
        .GroupBy(x => x.Item1, x => x.Item2).ToDictionary(g => g.Key, g => g.ToHashSet());

    private static readonly HashSet<string>.AlternateLookup<ReadOnlySpan<char>> PinyinBySpan = Pinyin.GetAlternateLookup<ReadOnlySpan<char>>();
    private static readonly Dictionary<string, HashSet<string>>.AlternateLookup<ReadOnlySpan<char>> SpellingsBySpan = Spellings.GetAlternateLookup<ReadOnlySpan<char>>();

    // Worked out once for every syllable and shared read-only, not per name.
    private static readonly FrozenDictionary<string, (SyllableReadings Pinyin, SyllableReadings TaiwanStyle)> ReadingsOf =
        Pinyin.Concat(Spellings.Keys).Distinct(StringComparer.Ordinal)
            .ToFrozenDictionary(s => s, s => (SyllableReadings.Of(Readings(s, false)), SyllableReadings.Of(Readings(s, true))), StringComparer.Ordinal);

    // Data/hanzi-pinyin.txt rows: Pinyin, then every character with that reading.
    private static readonly Dictionary<int, string[]> HanziReadings = BuildHanzi();

    private static Dictionary<int, string[]> BuildHanzi()
    {
        var map = new Dictionary<int, List<string>>();
        foreach (var l in EmbeddedTables.Lines("hanzi-pinyin.txt"))
        {
            var tab = l.IndexOf('\t', StringComparison.Ordinal);
            foreach (var r in l[(tab + 1)..].EnumerateRunes())
                (map.TryGetValue(r.Value, out var list) ? list : map[r.Value] = []).Add(l[..tab]);
        }
        return map.ToDictionary(e => e.Key, e => e.Value.ToArray());
    }
}

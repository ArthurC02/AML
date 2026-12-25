using System.Collections.Frozen;
using System.Text;
using Aml.Core.SharedKernel.TextCleaning;

namespace Aml.Core.SharedKernel.Normalization.NameForms;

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

    public static IReadOnlyList<string> ReadingKeys(string name)
    {
        var n = TextFolding.Nfkc(name);
        if (HasHanzi(n)) return HanziReadingKeys(n);
        return SyllableReadingsPerWordOrder(name)?.SelectMany(o => Product(Array.ConvertAll(o, r => r.InOrder)).Take(MaxReadingKeys)).Distinct().ToList() ?? [];
    }

    public const int MaxReadingKeys = 64;

    private static bool HasHanzi(string name)
    {
        if (Ascii.IsValid(name)) return false;
        var runes = name.EnumerateRunes();
        var found = false;
        while (!found && runes.MoveNext()) found = HanziReadings.ContainsKey(runes.Current.Value);
        return found;
    }

    private static List<string> HanziReadingKeys(string name)
    {
        var sets = new List<string[]>();
        var runes = name.EnumerateRunes();
        var readable = true;
        while (readable && runes.MoveNext()) readable = AddReadings(runes.Current, sets);
        return readable ? Product(sets).Take(MaxReadingKeys).ToList() : [];
    }

    private static bool AddReadings(Rune r, List<string[]> sets)
    {
        if (!HanziReadings.TryGetValue(r.Value, out var readings)) return !IsUnreadUnknownOrOtherScript(r);
        sets.Add(readings);
        return true;
    }

    private static bool IsUnreadUnknownOrOtherScript(Rune r) =>
        TextCharacters.IsUnrenderable(r) || (!Rune.IsWhiteSpace(r) && !Rune.IsPunctuation(r));

    private static IEnumerable<string> Product(IReadOnlyList<string[]> options)
    {
        if (options.Any(o => o.Length == 0)) yield break;
        var pick = new int[options.Count];
        var parts = new string[options.Count];
        do yield return Picked(options, pick, parts);
        while (NextPick(options, pick));
    }

    private static string Picked(IReadOnlyList<string[]> options, int[] pick, string[] parts)
    {
        for (var i = 0; i < options.Count; i++) parts[i] = options[i][pick[i]];
        return string.Concat(parts);
    }

    private static bool NextPick(IReadOnlyList<string[]> options, int[] pick)
    {
        var last = options.Count - 1;
        while (last >= 0 && ++pick[last] == options[last].Length) pick[last--] = 0;
        return last >= 0;
    }

    private static List<SyllableReadings[]>? SyllableReadingsPerWordOrder(string name)
    {
        var words = NameComparison.NameTokens(name).SelectMany(w => w.Split([',', '.'], StringSplitOptions.RemoveEmptyEntries)).ToArray();
        if (words.Length == 0) return null;
        var taiwanStyle = words.Any(w => w.Contains('-', StringComparison.Ordinal));
        var readingsPerWord = new List<SyllableReadings[]>();
        var read = 0;
        while (read < words.Length && Syllables(words[read]) is { } s)
        {
            readingsPerWord.Add(Array.ConvertAll(s, x => taiwanStyle ? ReadingsOf[x].TaiwanStyle : ReadingsOf[x].Pinyin));
            read++;
        }
        if (read < words.Length) return null;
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
        var parts = word.Split('-', StringSplitOptions.RemoveEmptyEntries);
        var split = 0;
        while (split < parts.Length && AddSyllables(parts[split], acc)) split++;
        return split == parts.Length && acc.Count > 0 ? [.. acc] : null;
    }

    private static bool AddSyllables(string hyphenPart, List<string> acc)
    {
        var key = NameComparison.NameKey(hyphenPart);
        return key.Length is > 0 and <= MaxWordLetters && key.All(char.IsAsciiLetter) && Split(key, 0, acc, new bool[key.Length]);
    }

    public const int MaxWordLetters = 48;

    private static bool Split(string s, int i, List<string> acc, bool[] failed)
    {
        if (i == s.Length) return true;
        if (failed[i]) return false;
        var n = Math.Min(LongestSyllable, s.Length - i);
        while (n > 0 && !SplitAfterSyllable(s, i, n, acc, failed)) n--;
        if (n > 0) return true;
        failed[i] = true;
        return false;
    }

    private static bool SplitAfterSyllable(string s, int i, int n, List<string> acc, bool[] failed)
    {
        var candidate = s.AsSpan(i, n);
        if (!PinyinBySpan.TryGetValue(candidate, out var syllable) && !SpellingsBySpan.TryGetValue(candidate, out syllable, out _)) return false;
        acc.Add(syllable);
        if (Split(s, i + n, acc, failed)) return true;
        acc.RemoveAt(acc.Count - 1);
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

    private static readonly (string Spelling, string Pinyin)[] PassportSpellings = [("LEE", "LI"), ("JENN", "REN"), ("JONG", "ZHONG"), ("SOONG", "SONG")];

    private static readonly Dictionary<string, HashSet<string>> Spellings = Rows
        .SelectMany(r => new[] { (r[WadeGilesPassportColumn], r[PinyinColumn]), (r[TongyongColumn], r[PinyinColumn]) })
        .Concat(PassportSpellings)
        .GroupBy(x => x.Item1, x => x.Item2).ToDictionary(g => g.Key, g => g.ToHashSet());

    private static readonly HashSet<string>.AlternateLookup<ReadOnlySpan<char>> PinyinBySpan = Pinyin.GetAlternateLookup<ReadOnlySpan<char>>();
    private static readonly Dictionary<string, HashSet<string>>.AlternateLookup<ReadOnlySpan<char>> SpellingsBySpan = Spellings.GetAlternateLookup<ReadOnlySpan<char>>();

    private static readonly FrozenDictionary<string, (SyllableReadings Pinyin, SyllableReadings TaiwanStyle)> ReadingsOf =
        Pinyin.Concat(Spellings.Keys).Distinct(StringComparer.Ordinal)
            .ToFrozenDictionary(s => s, s => (SyllableReadings.Of(Readings(s, false)), SyllableReadings.Of(Readings(s, true))), StringComparer.Ordinal);

    private static readonly Dictionary<int, string[]> HanziReadings = BuildHanzi();

    private static Dictionary<int, string[]> BuildHanzi() =>
        EmbeddedTables.Lines("hanzi-pinyin.txt")
            .Select(l => l.Split('\t', 2))
            .SelectMany(row => row[1].EnumerateRunes(), (row, r) => (Character: r.Value, Reading: row[0]))
            .GroupBy(x => x.Character, x => x.Reading)
            .ToDictionary(g => g.Key, g => g.ToArray());
}

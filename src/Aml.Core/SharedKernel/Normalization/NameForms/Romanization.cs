using System.Collections.Frozen;
using System.Text;
using Aml.Core.SharedKernel.TextCleaning;

namespace Aml.Core.SharedKernel.Normalization.NameForms;

public static class Romanization
{
    public const int MaxReadingKeys = 64;
    public const int MaxWordLetters = 48;

    private const int MinSyllables = 2;
    private const int LongestSyllable = 6;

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

    private static readonly Dictionary<int, string[]> HanziReadings =
        EmbeddedTables.Lines("hanzi-pinyin.txt")
            .Select(l => l.Split('\t', 2))
            .SelectMany(row => row[1].EnumerateRunes(), (row, r) => (Character: r.Value, Reading: row[0]))
            .GroupBy(x => x.Character, x => x.Reading)
            .ToDictionary(g => g.Key, g => g.ToArray());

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

    public static bool SameReading(string a, string b)
    {
        var x = SyllableReadingsPerWordOrder(a);
        var y = SyllableReadingsPerWordOrder(b);
        return x is not null && y is [{ Length: >= MinSyllables } sourceOrder, ..]
            && x.Any(o => o.Length == sourceOrder.Length && o.Zip(sourceOrder).All(t => t.First.Set.Overlaps(t.Second.Set)));
    }

    public static IReadOnlyList<string> ReadingKeys(string name)
    {
        var n = TextFolding.Nfkc(name);
        if (HasHanzi(n)) return HanziReadingKeys(n);
        return SyllableReadingsPerWordOrder(name)?.SelectMany(o => Product(Array.ConvertAll(o, r => r.InOrder)).Take(MaxReadingKeys)).Distinct().ToList() ?? [];
    }

    private static bool HasHanzi(string name) => !Ascii.IsValid(name) && name.EnumerateRunes().Any(r => HanziReadings.ContainsKey(r.Value));

    private static List<string> HanziReadingKeys(string name)
    {
        var sets = new List<string[]>();
        return name.EnumerateRunes().All(r => AddReadings(r, sets)) ? Product(sets).Take(MaxReadingKeys).ToList() : [];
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
        var pick = new int[options.Count];
        var parts = new string[options.Count];
        if (options.Any(o => o.Length == 0)) yield break;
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
        var taiwanStyle = words.Any(w => w.Contains('-', StringComparison.Ordinal));
        var readings = new List<SyllableReadings[]>();
        while (readings.Count < words.Length && Syllables(words[readings.Count]) is { } syllables)
            readings.Add(Array.ConvertAll(syllables, s => taiwanStyle ? ReadingsOf[s].TaiwanStyle : ReadingsOf[s].Pinyin));
        if (words.Length == 0 || readings.Count < words.Length) return null;
        return WordOrders(readings).Select(o => o.SelectMany(x => x).ToArray()).ToList();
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
        var syllables = new List<string>();
        return word.Split('-', StringSplitOptions.RemoveEmptyEntries).All(part => AddSyllables(part, syllables)) && syllables.Count > 0 ? [.. syllables] : null;
    }

    private static bool AddSyllables(string hyphenPart, List<string> syllables)
    {
        var key = NameComparison.NameKey(hyphenPart);
        return key.Length is > 0 and <= MaxWordLetters && key.All(char.IsAsciiLetter) && new SyllableSplit(key, syllables).From(0);
    }

    private sealed class SyllableSplit(string letters, List<string> syllables)
    {
        private readonly bool[] _failed = new bool[letters.Length];

        public bool From(int at)
        {
            var length = Math.Min(LongestSyllable, letters.Length - at);
            if (at == letters.Length || _failed[at]) return at == letters.Length;
            while (length > 0 && !From(at, length)) length--;
            _failed[at] = length == 0;
            return length > 0;
        }

        private bool From(int at, int length)
        {
            var written = letters.AsSpan(at, length);
            if (!PinyinBySpan.TryGetValue(written, out var syllable) && !SpellingsBySpan.TryGetValue(written, out syllable, out _)) return false;
            syllables.Add(syllable);
            if (From(at + length)) return true;
            syllables.RemoveAt(syllables.Count - 1);
            return false;
        }
    }
}

using System.Text;
using Aml.Core.SharedKernel;
using Aml.Core.SharedKernel.Normalization;

namespace Aml.Core.PartiesAndLists.Retrieval;

internal static class NameTerms
{
    private const int CjkGramLength = 2;
    private const int LatinGramLength = 3;
    private const int MaxCjkNameLengthWithUnigrams = 3;
    private const string StartMark = "^";
    private const string EndMark = "$";
    private const int MaxStackallocInts = 256;

    public static string Key(string name) => NameComparison.NameKey(name, true);

    /// <summary>A Chinese word becomes one term per character.</summary>
    public static string[] Tokens(string name)
    {
        var tokens = new List<string>();
        foreach (var word in name.Split(WordSeparators, StringSplitOptions.RemoveEmptyEntries))
        {
            var key = Key(word);
            if (key.Length == 0) continue;
            tokens.AddRange(WordTerms(key));
        }
        return [.. tokens];
    }

    private static IEnumerable<string> WordTerms(string key) => IsCjk(key) ? key.EnumerateRunes().Select(r => r.ToString()) : [key];

    private static readonly char[] WordSeparators = TextCharacters.NameTermSeparators.ToCharArray();

    /// <summary>
    /// The key's n-grams with start and end marks (two characters for Chinese, three otherwise), plus single characters for a
    /// short Chinese name; each gram costs one string slice and nothing else.
    /// </summary>
    public static HashSet<string> Grams(string key)
    {
        var grams = new HashSet<string>(StringComparer.Ordinal);
        if (key.Length == 0) return grams;
        var marked = StartMark + key + EndMark;
        Span<int> starts = marked.Length < MaxStackallocInts ? stackalloc int[marked.Length + 1] : new int[marked.Length + 1];
        var codePoints = 0;
        for (var i = 0; i < marked.Length; i += Rune.GetRuneAt(marked, i).Utf16SequenceLength) starts[codePoints++] = i;
        starts[codePoints] = marked.Length;

        var cjk = IsCjk(key);
        var n = cjk ? CjkGramLength : LatinGramLength;
        for (var i = 0; i + n <= codePoints; i++) grams.Add(marked[starts[i]..starts[i + n]]);
        var keyCodePoints = codePoints - 2;
        if (cjk && keyCodePoints <= MaxCjkNameLengthWithUnigrams)
            for (var i = 1; i <= keyCodePoints; i++) grams.Add(marked[starts[i]..starts[i + 1]]);
        return grams;
    }

    public static HashSet<string> ReadingKeys(string name) => Romanization.ReadingKeys(name).ToHashSet(StringComparer.Ordinal);

    public static bool IsCjk(string key) => key.EnumerateRunes().Any(TextCharacters.IsNameTermIdeograph);
}

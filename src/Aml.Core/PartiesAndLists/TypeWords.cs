using System.Text.RegularExpressions;
using Aml.Core.SharedKernel.TextCleaning;

namespace Aml.Core.PartiesAndLists;

/// <summary>Shared by a party's type and a list record's type; split it only when a real difference appears.</summary>
internal static partial class TypeWords
{
    private static readonly string[] NaturalCjkWords = ["個人", "个人", "自然人"];
    private static readonly HashSet<string> NaturalLatinWords = ["person", "individual"];
    private static readonly HashSet<string> AllowedLatinWords =
        ["natural", "private", "personal", "retail", "domestic", "foreign", "local", "resident", "customer", "client", "account", "sole", "kyc", "a", "an", "the"];

    internal static readonly string[] AllowedCjkWords =
        ["本國", "本国", "外國", "外国", "境內", "境内", "境外", "國內", "国内", "國外", "国外", "居民", "非居民", "外籍", "本籍", "本行", "居住", "高資產",
        "一般", "戶", "户", "客戶", "客户", "帳戶", "账户"];

    internal static readonly HashSet<string> VesselTypes = new(StringComparer.OrdinalIgnoreCase) { "Vessel", "Ship", "船舶" };

    /// <summary>A word of a type value: whether it marks the type, and how many tokens it spans.</summary>
    internal readonly record struct Word(bool Marks, int Length);

    /// <summary>Whether every word of the value is allowed (a null word refuses it) and one marks it.</summary>
    internal static bool Holds(List<string> tokens, Func<List<string>, int, Word?> wordAt)
    {
        var (marked, at) = (false, 0);
        while (at < tokens.Count && wordAt(tokens, at) is { } word)
        {
            marked |= word.Marks;
            at += word.Length;
        }
        return at >= tokens.Count && marked;
    }

    internal static bool HoldsNaturalPerson(string value) => Holds(Tokens(value), NaturalWord);

    private static Word? NaturalWord(List<string> tokens, int i)
    {
        var t = tokens[i];
        if (!char.IsAsciiLetter(t[0])) return CjkWords(t, NaturalCjkWords) is { } marks ? new(marks, 1) : null;
        if (NaturalLatinWords.Contains(t)) return new(true, 1);
        return AllowedLatinWords.Contains(t) || IsNonResident(tokens, i) ? new(false, 1) : null;
    }

    // non only as non-resident: Non-individual, Non Person are no natural person.
    internal static bool IsNonResident(List<string> tokens, int i) => tokens[i] == "non" && i + 1 < tokens.Count && tokens[i + 1] == "resident";

    internal static List<string> Tokens(string value) =>
        [.. Separators().Split(TextFolding.Nfkc(value).ToLowerInvariant()).SelectMany(piece => LatinOrOther().Matches(piece).Select(m => m.Value))];

    /// <summary>Null when the run cannot be split wholly into marked and allowed words; else whether one is marked.</summary>
    internal static bool? CjkWords(string run, string[] marked)
    {
        var best = new bool?[run.Length + 1];
        best[run.Length] = false;
        for (var i = run.Length - 1; i >= 0; i--) best[i] = SplitFrom(run, i, marked, best);
        return best[0];
    }

    // best already holds every later position's split.
    private static bool? SplitFrom(string run, int at, string[] marked, bool?[] best)
    {
        bool? split = null;
        foreach (var w in marked.Concat(AllowedCjkWords).Where(w => at + w.Length <= run.Length && string.CompareOrdinal(run, at, w, 0, w.Length) == 0))
            split = best[at + w.Length] is { } rest ? (split ?? false) || rest || marked.Contains(w) : split;
        return split;
    }

    // Any other character (a symbol such as ¬ or ≠) must be part of an allowed word, so it makes the value no natural person.
    [GeneratedRegex(@"[\s()（）\[\]【】,，、/／:：.\-]+", RegexOptions.CultureInvariant)]
    private static partial Regex Separators();

    [GeneratedRegex(@"[a-z]+|[^a-z]+", RegexOptions.CultureInvariant)]
    private static partial Regex LatinOrOther();
}

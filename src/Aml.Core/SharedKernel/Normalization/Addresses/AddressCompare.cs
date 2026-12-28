using System.Text.RegularExpressions;
using Aml.Core.SharedKernel.Normalization.NameForms;

namespace Aml.Core.SharedKernel.Normalization.Addresses;

public static partial class AddressCompare
{
    public const double JaccardThreshold = 0.5;

    public static double Jaccard(string a, string b)
    {
        var (ofA, ofB) = (Tokens(a), Tokens(b));
        return ofA.Count == 0 && ofB.Count == 0 ? 0 : (double)ofA.Intersect(ofB).Count() / ofA.Union(ofB).Count();
    }

    private static HashSet<string> Tokens(string text)
    {
        var tokens = new HashSet<string>();
        foreach (Match word in Word().Matches(text)) AddWordTokens(tokens, NameComparison.NameKey(word.Value));
        return tokens;
    }

    private static void AddWordTokens(HashSet<string> tokens, string word)
    {
        if (word.Length == 0) return;
        if (word.Length > 1 && CjkText.HasCjk(word)) tokens.UnionWith(CharacterBigrams(word));
        else tokens.Add(word);
    }

    private static IEnumerable<string> CharacterBigrams(string word) => Enumerable.Range(0, word.Length - 1).Select(i => word.Substring(i, 2));

    [GeneratedRegex(@"[\p{L}\p{N}]+")]
    private static partial Regex Word();
}

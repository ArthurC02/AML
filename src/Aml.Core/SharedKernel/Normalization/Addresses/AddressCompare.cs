using System.Text.RegularExpressions;
using Aml.Core.SharedKernel.Normalization.NameForms;

namespace Aml.Core.SharedKernel.Normalization.Addresses;

public static partial class AddressCompare
{
    // ponytail: placeholder threshold pending calibration (open question); it labels the detail only, never support.
    public const double JaccardThreshold = 0.5;

    public static double Jaccard(string a, string b)
    {
        var x = Tokens(a);
        var y = Tokens(b);
        return x.Count == 0 && y.Count == 0 ? 0 : (double)x.Intersect(y).Count() / x.Union(y).Count();
    }

    private static HashSet<string> Tokens(string text)
    {
        var tokens = new HashSet<string>();
        foreach (Match w in Word().Matches(CjkText.HalfWidth(text))) AddWordTokens(tokens, NameComparison.NameKey(w.Value));
        return tokens;
    }

    // A CJK word of two or more characters as its character bigrams, any other word whole.
    private static void AddWordTokens(HashSet<string> tokens, string t)
    {
        if (t.Length == 0) return;
        if (t.Any(CjkText.IsCjk) && t.Length > 1) tokens.UnionWith(CharacterBigrams(t));
        else tokens.Add(t);
    }

    private static IEnumerable<string> CharacterBigrams(string t) => Enumerable.Range(0, t.Length - 1).Select(i => t.Substring(i, 2));

    [GeneratedRegex(@"[\p{L}\p{N}]+")]
    private static partial Regex Word();
}

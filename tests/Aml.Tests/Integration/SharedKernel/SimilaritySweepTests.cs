using System.Text;
using Aml.Core.SharedKernel.Normalization.NameForms;

namespace Aml.Tests.Integration.SharedKernel;

[Integration(typeof(Similarity))]
public class SimilaritySweepTests
{
    private static int[] CodePoints(string s) => s.EnumerateRunes().Select(r => r.Value).ToArray();

    private static int TextbookLevenshtein(string x, string y)
    {
        var (a, b) = (CodePoints(x), CodePoints(y));
        var prev = Enumerable.Range(0, b.Length + 1).ToArray();
        for (var i = 1; i <= a.Length; i++)
        {
            var cur = new int[b.Length + 1];
            cur[0] = i;
            for (var j = 1; j <= b.Length; j++)
                cur[j] = Math.Min(Math.Min(cur[j - 1], prev[j]) + 1, prev[j - 1] + (a[i - 1] == b[j - 1] ? 0 : 1));
            prev = cur;
        }
        return prev[b.Length];
    }

    private static double TextbookJaroWinkler(string x, string y)
    {
        if (x == y) return 1;
        var (a, b) = (CodePoints(x), CodePoints(y));
        if (a.Length == 0 || b.Length == 0) return 0;
        var matched = Matched(a, b);
        if (matched.Count == 0) return 0;
        double m = matched.Count;
        var jaro = (m / a.Length + m / b.Length + (m - Transpositions(a, b, matched) / 2.0) / m) / 3;
        if (jaro <= Similarity.JaroWinklerBoostThreshold) return jaro;
        var prefix = 0;
        while (prefix < Math.Min(4, Math.Min(a.Length, b.Length)) && a[prefix] == b[prefix]) prefix++;
        return jaro + prefix * 0.1 * (1 - jaro);
    }

    private static (bool[] A, bool[] B, int Count) Matched(int[] a, int[] b)
    {
        var window = Math.Max(0, Math.Max(a.Length, b.Length) / 2 - 1);
        var ma = new bool[a.Length];
        var mb = new bool[b.Length];
        var matches = 0;
        for (var i = 0; i < a.Length; i++)
            for (var j = Math.Max(0, i - window); j < Math.Min(b.Length, i + window + 1); j++)
                if (!mb[j] && a[i] == b[j]) { ma[i] = mb[j] = true; matches++; break; }
        return (ma, mb, matches);
    }

    private static int Transpositions(int[] a, int[] b, (bool[] A, bool[] B, int Count) matched)
    {
        var transpositions = 0;
        for (int i = 0, k = 0; i < a.Length; i++)
        {
            if (!matched.A[i]) continue;
            while (!matched.B[k]) k++;
            if (a[i] != b[k++]) transpositions++;
        }
        return transpositions;
    }

    private static readonly string[][] Alphabets = [["A", "B", "C"], ["陳", "志", "明", "𥕢"], ["A", "B", "陳", "𥕢", "?"]];

    private static string RandomString(Random random, string[] alphabet, int codePoints)
    {
        var s = new StringBuilder();
        for (var i = 0; i < codePoints; i++) s.Append(alphabet[random.Next(alphabet.Length)]);
        return s.ToString();
    }

    [Fact]
    public void Bit_parallel_levenshtein_and_jaro_winkler_equal_the_textbook_algorithms()
    {
        var random = new Random(20261106);
        for (var n = 0; n < 4000; n++)
        {
            var alphabet = Alphabets[n % Alphabets.Length];
            var x = RandomString(random, alphabet, random.Next(0, 81));
            var y = random.Next(4) == 0 ? x : RandomString(random, alphabet, random.Next(0, 81));
            Assert.Equal(TextbookLevenshtein(x, y), Similarity.Levenshtein(x, y));
            Assert.Equal(TextbookJaroWinkler(x, y), Similarity.JaroWinkler(x, y));
        }
    }

}

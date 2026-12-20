using Aml.Core.SharedKernel.Normalization.NameForms;

namespace Aml.Tests.Unit.SharedKernel;

/// <summary>
/// Levenshtein counts edits per code point, and sixty-four code points run bit-parallel while sixty-five fall back with
/// the same results.
/// </summary>
[Unit(typeof(Similarity))]
public class SimilarityTests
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
        var window = Math.Max(0, Math.Max(a.Length, b.Length) / 2 - 1);
        var ma = new bool[a.Length];
        var mb = new bool[b.Length];
        var matches = 0;
        for (var i = 0; i < a.Length; i++)
            for (var j = Math.Max(0, i - window); j < Math.Min(b.Length, i + window + 1); j++)
                if (!mb[j] && a[i] == b[j]) { ma[i] = mb[j] = true; matches++; break; }
        if (matches == 0) return 0;
        var transpositions = 0;
        for (int i = 0, k = 0; i < a.Length; i++)
        {
            if (!ma[i]) continue;
            while (!mb[k]) k++;
            if (a[i] != b[k++]) transpositions++;
        }
        double m = matches;
        var jaro = (m / a.Length + m / b.Length + (m - transpositions / 2.0) / m) / 3;
        if (jaro <= Similarity.JaroWinklerBoostThreshold) return jaro;
        var prefix = 0;
        while (prefix < Math.Min(4, Math.Min(a.Length, b.Length)) && a[prefix] == b[prefix]) prefix++;
        return jaro + prefix * 0.1 * (1 - jaro);
    }

    [Theory]
    [InlineData("", "", 0)]
    [InlineData("", "ABC", 3)]
    [InlineData("ABC", "", 3)]
    [InlineData("KITTEN", "SITTING", 3)]
    [InlineData("張文華", "張聞華", 1)]
    public void Levenshtein_counts_edits_per_code_point(string x, string y, int distance) =>
        Assert.Equal(distance, Similarity.Levenshtein(x, y));

    [Fact]
    public void Sixty_four_code_points_run_bit_parallel_and_sixty_five_fall_back_with_the_same_results()
    {
        var a64 = new string('A', 63) + "B";
        var b64 = "B" + new string('A', 63);
        Assert.Equal(TextbookLevenshtein(a64, b64), Similarity.Levenshtein(a64, b64));
        Assert.Equal(TextbookJaroWinkler(a64, b64), Similarity.JaroWinkler(a64, b64));
        Assert.Equal(TextbookLevenshtein(a64 + "C", b64), Similarity.Levenshtein(a64 + "C", b64));
        Assert.Equal(TextbookJaroWinkler(a64 + "C", b64), Similarity.JaroWinkler(a64 + "C", b64));
    }
}

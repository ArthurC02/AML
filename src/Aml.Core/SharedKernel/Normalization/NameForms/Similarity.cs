using System.Text;
using Aml.Core.SharedKernel.TextCleaning;

namespace Aml.Core.SharedKernel.Normalization.NameForms;

public static class Similarity
{
    public const int MaxCompared = 256;
    public const double JaroWinklerBoostThreshold = 0.7;

    private const int MaxPrefixLength = 4;
    private const double PrefixScale = 0.1;

    private static ReadOnlySpan<Rune> Compared(string s, Span<Rune> buffer)
    {
        var count = 0;
        foreach (var r in TextCharacters.Head(s, MaxCompared).EnumerateRunes()) buffer[count++] = r;
        return buffer[..count];
    }

    public static int Levenshtein(string x, string y)
    {
        var a = Compared(x, stackalloc Rune[MaxCompared]);
        var b = Compared(y, stackalloc Rune[MaxCompared]);
        Span<int> row = stackalloc int[b.Length + 1];
        for (var j = 0; j < row.Length; j++) row[j] = j;
        foreach (var c in a) NextRow(row, c, b);
        return row[^1];
    }

    private static void NextRow(Span<int> row, Rune c, ReadOnlySpan<Rune> b)
    {
        var diagonal = row[0]++;
        for (var j = 0; j < b.Length; j++)
            (diagonal, row[j + 1]) = (row[j + 1], Math.Min(Math.Min(row[j], row[j + 1]) + 1, diagonal + (c == b[j] ? 0 : 1)));
    }

    public static double JaroWinkler(string x, string y)
    {
        if (x == y) return 1;
        var a = Compared(x, stackalloc Rune[MaxCompared]);
        var b = Compared(y, stackalloc Rune[MaxCompared]);
        var jaro = Jaro(a, b);
        return jaro <= JaroWinklerBoostThreshold ? jaro : jaro + Math.Min(MaxPrefixLength, a.CommonPrefixLength(b)) * PrefixScale * (1 - jaro);
    }

    private static double Jaro(ReadOnlySpan<Rune> a, ReadOnlySpan<Rune> b)
    {
        var window = Math.Max(0, Math.Max(a.Length, b.Length) / 2 - 1);
        Span<Rune> common = stackalloc Rune[a.Length];
        Span<bool> matched = stackalloc bool[b.Length];
        var count = 0;
        for (var i = 0; i < a.Length; i++)
        {
            var near = Math.Clamp(i - window, 0, b.Length)..Math.Min(b.Length, i + window + 1);
            common[count] = a[i];
            count += MatchFirst(a[i], b[near], matched[near]);
        }
        var transposed = Transposed(common, b, matched);
        return count == 0 ? 0 : ((double)count / a.Length + (double)count / b.Length + (count - transposed / 2.0) / count) / 3;
    }

    private static int MatchFirst(Rune c, ReadOnlySpan<Rune> near, Span<bool> matched)
    {
        var at = 0;
        while (at < near.Length && (matched[at] || c != near[at])) at++;
        if (at == near.Length) return 0;
        matched[at] = true;
        return 1;
    }

    private static int Transposed(ReadOnlySpan<Rune> common, ReadOnlySpan<Rune> b, ReadOnlySpan<bool> matched)
    {
        var (transposed, at) = (0, 0);
        for (var k = 0; k < b.Length; k++)
            transposed += matched[k] && common[at++] != b[k] ? 1 : 0;
        return transposed;
    }
}

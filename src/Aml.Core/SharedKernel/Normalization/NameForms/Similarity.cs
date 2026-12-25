using System.Numerics;
using Aml.Core.SharedKernel.TextCleaning;

namespace Aml.Core.SharedKernel.Normalization.NameForms;

public static class Similarity
{
    public const int MaxCompared = 256;
    public const double JaroWinklerBoostThreshold = 0.7;

    private const int WordBits = 64;
    private const int MaxPrefixLength = 4;
    private const double PrefixScale = 0.1;

    private static string Capped(string s) => TextCharacters.Head(s, MaxCompared);

    private static bool HasSurrogates(string s) => s.AsSpan().ContainsAnyInRange('\uD800', '\uDFFF');

    private static ReadOnlySpan<int> CodePoints(string s, Span<int> buffer)
    {
        var count = 0;
        foreach (var r in s.EnumerateRunes()) buffer[count++] = r.Value;
        return buffer[..count];
    }

    public static int Levenshtein(string x, string y)
    {
        var (a, b) = (Capped(x), Capped(y));
        return HasSurrogates(a) || HasSurrogates(b)
            ? Levenshtein(CodePoints(a, stackalloc int[a.Length]), CodePoints(b, stackalloc int[b.Length])) : Levenshtein<char>(a, b);
    }

    private static int Levenshtein<T>(ReadOnlySpan<T> a, ReadOnlySpan<T> b) where T : unmanaged, IEquatable<T>
    {
        if (a.Length == 0) return b.Length;
        return a.Length <= WordBits ? BitParallelLevenshtein(a, b) : DynamicProgrammingLevenshtein(a, b);
    }

    private static int BitParallelLevenshtein<T>(ReadOnlySpan<T> a, ReadOnlySpan<T> b) where T : unmanaged, IEquatable<T>
    {
        var positions = new PositionsOf<T>(a, stackalloc T[a.Length], stackalloc ulong[a.Length]);
        var lastRow = 1UL << (a.Length - 1);
        var (plusVertical, minusVertical) = (a.Length == WordBits ? ulong.MaxValue : (1UL << a.Length) - 1, 0UL);
        var distance = a.Length;
        ulong equal, crossVertical, crossHorizontal, plusHorizontal, minusHorizontal;
        foreach (var c in b)
        {
            equal = positions.Of(c);
            crossVertical = equal | minusVertical;
            crossHorizontal = (((equal & plusVertical) + plusVertical) ^ plusVertical) | equal;
            plusHorizontal = minusVertical | ~(crossHorizontal | plusVertical);
            minusHorizontal = plusVertical & crossHorizontal;
            distance += ((plusHorizontal & lastRow) != 0 ? 1 : 0) - ((minusHorizontal & lastRow) != 0 ? 1 : 0);
            plusHorizontal = (plusHorizontal << 1) | 1;
            minusHorizontal <<= 1;
            plusVertical = minusHorizontal | ~(crossVertical | plusHorizontal);
            minusVertical = plusHorizontal & crossVertical;
        }
        return distance;
    }

    private static int DynamicProgrammingLevenshtein<T>(ReadOnlySpan<T> a, ReadOnlySpan<T> b) where T : unmanaged, IEquatable<T>
    {
        var row = Enumerable.Range(0, b.Length + 1).ToArray();
        foreach (var c in a) row = NextRow(row, c, b);
        return row[b.Length];
    }

    private static int[] NextRow<T>(int[] prev, T c, ReadOnlySpan<T> b) where T : unmanaged, IEquatable<T>
    {
        var cur = new int[b.Length + 1];
        cur[0] = prev[0] + 1;
        for (var j = 1; j <= b.Length; j++)
            cur[j] = Math.Min(Math.Min(cur[j - 1], prev[j]) + 1, prev[j - 1] + (c.Equals(b[j - 1]) ? 0 : 1));
        return cur;
    }

    public static double JaroWinkler(string x, string y)
    {
        var (a, b) = (Capped(x), Capped(y));
        if (x == y) return 1;
        return HasSurrogates(a) || HasSurrogates(b)
            ? JaroWinkler(CodePoints(a, stackalloc int[a.Length]), CodePoints(b, stackalloc int[b.Length])) : JaroWinkler<char>(a, b);
    }

    private static double JaroWinkler<T>(ReadOnlySpan<T> a, ReadOnlySpan<T> b) where T : unmanaged, IEquatable<T>
    {
        var jaro = a.Length <= WordBits && b.Length <= WordBits ? BitParallelJaro(a, b) : Jaro(a, b);
        return jaro <= JaroWinklerBoostThreshold ? jaro : jaro + CommonPrefixLength(a, b) * PrefixScale * (1 - jaro);
    }

    private static int CommonPrefixLength<T>(ReadOnlySpan<T> a, ReadOnlySpan<T> b) where T : unmanaged, IEquatable<T> =>
        Math.Min(MaxPrefixLength, a.CommonPrefixLength(b));

    private static int MatchingWindow(int lengthA, int lengthB) => Math.Max(0, Math.Max(lengthA, lengthB) / 2 - 1);

    private readonly record struct MatchedCharacters(int Count, int Transposed)
    {
        public double Jaro(int lengthA, int lengthB) =>
            Count == 0 ? 0 : ((double)Count / lengthA + (double)Count / lengthB + (Count - Transposed / 2.0) / Count) / 3;
    }

    private static double BitParallelJaro<T>(ReadOnlySpan<T> a, ReadOnlySpan<T> b) where T : unmanaged, IEquatable<T>
    {
        var positionsInB = new PositionsOf<T>(b, stackalloc T[b.Length], stackalloc ulong[b.Length]);
        var window = MatchingWindow(a.Length, b.Length);
        var (matchedA, matchedB, match) = (0UL, 0UL, 0UL);
        var transposed = 0;
        for (var i = 0; i < a.Length; i++)
        {
            match = FirstInWindow(positionsInB.Of(a[i]) & ~matchedB, Math.Max(0, i - window), Math.Min(b.Length, i + window + 1));
            matchedB |= match;
            matchedA |= match == 0 ? 0 : 1UL << i;
        }
        for (var (restA, restB) = (matchedA, matchedB); restA != 0; restA &= restA - 1, restB &= restB - 1)
            transposed += a[BitOperations.TrailingZeroCount(restA)].Equals(b[BitOperations.TrailingZeroCount(restB)]) ? 0 : 1;
        return new MatchedCharacters(BitOperations.PopCount(matchedA), transposed).Jaro(a.Length, b.Length);
    }

    private static ulong FirstInWindow(ulong positions, int from, int to)
    {
        var candidates = from < to ? positions & Range(from, to) : 0;
        return candidates & (0 - candidates);
    }

    private static ulong Range(int from, int to) =>
        (to - from == WordBits ? ulong.MaxValue : (1UL << (to - from)) - 1) << from;

    private static double Jaro<T>(ReadOnlySpan<T> a, ReadOnlySpan<T> b) where T : unmanaged, IEquatable<T>
    {
        var window = MatchingWindow(a.Length, b.Length);
        var (matchedA, matchedB) = (new bool[a.Length], new bool[b.Length]);
        var transposed = 0;
        Range near;
        for (var i = 0; i < a.Length; i++)
        {
            near = Math.Clamp(i - window, 0, b.Length)..Math.Min(b.Length, i + window + 1);
            matchedA[i] = MatchFirst(a[i], b[near], matchedB.AsSpan(near));
        }
        for (var (i, k) = (NextMatched(matchedA, 0), NextMatched(matchedB, 0)); i < a.Length; (i, k) = (NextMatched(matchedA, i + 1), NextMatched(matchedB, k + 1)))
            transposed += a[i].Equals(b[k]) ? 0 : 1;
        return new MatchedCharacters(matchedA.AsSpan().Count(true), transposed).Jaro(a.Length, b.Length);
    }

    private static int NextMatched(bool[] matched, int from)
    {
        while (from < matched.Length && !matched[from]) from++;
        return from;
    }

    private static bool MatchFirst<T>(T c, ReadOnlySpan<T> near, Span<bool> matched) where T : unmanaged, IEquatable<T>
    {
        var at = 0;
        while (at < near.Length && (matched[at] || !c.Equals(near[at]))) at++;
        return at < near.Length && (matched[at] = true);
    }

    private ref struct PositionsOf<T> where T : unmanaged, IEquatable<T>
    {
        private readonly Span<T> _characters;
        private readonly Span<ulong> _masks;
        private int _count;

        public PositionsOf(ReadOnlySpan<T> s, Span<T> characters, Span<ulong> masks)
        {
            _characters = characters;
            _masks = masks;
            for (var i = 0; i < s.Length; i++) _masks[Slot(s[i])] |= 1UL << i;
        }

        private int Slot(T character)
        {
            var at = _characters[.._count].IndexOf(character);
            if (at >= 0) return at;
            _characters[_count] = character;
            _masks[_count] = 0;
            return _count++;
        }

        public readonly ulong Of(T character)
        {
            var at = _characters[.._count].IndexOf(character);
            return at < 0 ? 0 : _masks[at];
        }
    }
}

using System.Numerics;
using Aml.Core.SharedKernel.TextCleaning;

namespace Aml.Core.SharedKernel.Normalization.NameForms;

/// <summary>
/// Per code point; a PARTIAL feature of the NAME group only. Up to 64 code points run bit-parallel, longer ones the textbook
/// dynamic program, with the same result bit for bit.
/// </summary>
public static class Similarity
{
    private const int WordBits = 64;
    private const int MaxStackallocCodePoints = 256;

    /// <summary>Both measures cost the product of the lengths, so a 1 MB "name" would take hours.</summary>
    public const int MaxCompared = 256;

    private static string Capped(string s) => TextCharacters.Head(s, MaxCompared);

    public static int Levenshtein(string x, string y)
    {
        (x, y) = (Capped(x), Capped(y));
        if (!HasSurrogates(x) && !HasSurrogates(y)) return Levenshtein<char>(x, y);
        Span<int> aBuffer = stackalloc int[Math.Min(x.Length, MaxStackallocCodePoints)];
        Span<int> bBuffer = stackalloc int[Math.Min(y.Length, MaxStackallocCodePoints)];
        return Levenshtein(CodePoints(x, aBuffer), CodePoints(y, bBuffer));
    }

    private static int Levenshtein<T>(ReadOnlySpan<T> a, ReadOnlySpan<T> b) where T : unmanaged, IEquatable<T>
    {
        if (a.Length == 0) return b.Length;
        return a.Length <= WordBits ? BitParallelLevenshtein(a, b) : DynamicProgrammingLevenshtein(a, b);
    }

    /// <summary>Hyyrö (2003), "A Bit-Vector Algorithm for Computing Levenshtein and Damerau Edit Distances", after Myers (1999).</summary>
    private static int BitParallelLevenshtein<T>(ReadOnlySpan<T> a, ReadOnlySpan<T> b) where T : unmanaged, IEquatable<T>
    {
        var positions = new PositionsOf<T>(a, stackalloc T[a.Length], stackalloc ulong[a.Length]);
        var lastRow = 1UL << (a.Length - 1);
        var plusVertical = a.Length == WordBits ? ulong.MaxValue : (1UL << a.Length) - 1;
        var minusVertical = 0UL;
        var distance = a.Length;
        foreach (var c in b)
        {
            var equal = positions.Of(c);
            var crossVertical = equal | minusVertical;
            var crossHorizontal = (((equal & plusVertical) + plusVertical) ^ plusVertical) | equal;
            var plusHorizontal = minusVertical | ~(crossHorizontal | plusVertical);
            var minusHorizontal = plusVertical & crossHorizontal;
            distance += (plusHorizontal & lastRow) != 0 ? 1 : 0;
            distance -= (minusHorizontal & lastRow) != 0 ? 1 : 0;
            // The first row grows by one per character of b: carry +1 into position 0.
            plusHorizontal = (plusHorizontal << 1) | 1;
            minusHorizontal <<= 1;
            plusVertical = minusHorizontal | ~(crossVertical | plusHorizontal);
            minusVertical = plusHorizontal & crossVertical;
        }
        return distance;
    }

    private static int DynamicProgrammingLevenshtein<T>(ReadOnlySpan<T> a, ReadOnlySpan<T> b) where T : unmanaged, IEquatable<T>
    {
        var prev = Enumerable.Range(0, b.Length + 1).ToArray();
        for (var i = 1; i <= a.Length; i++) prev = NextRow(prev, i, a[i - 1], b);
        return prev[b.Length];
    }

    private static int[] NextRow<T>(int[] prev, int i, T c, ReadOnlySpan<T> b) where T : unmanaged, IEquatable<T>
    {
        var cur = new int[b.Length + 1];
        cur[0] = i;
        for (var j = 1; j <= b.Length; j++)
            cur[j] = Math.Min(Math.Min(cur[j - 1], prev[j]) + 1, prev[j - 1] + (c.Equals(b[j - 1]) ? 0 : 1));
        return cur;
    }

    public static double JaroWinkler(string x, string y)
    {
        if (x == y) return 1;
        (x, y) = (Capped(x), Capped(y));
        if (!HasSurrogates(x) && !HasSurrogates(y)) return JaroWinkler<char>(x, y);
        Span<int> aBuffer = stackalloc int[Math.Min(x.Length, MaxStackallocCodePoints)];
        Span<int> bBuffer = stackalloc int[Math.Min(y.Length, MaxStackallocCodePoints)];
        return JaroWinkler(CodePoints(x, aBuffer), CodePoints(y, bBuffer));
    }

    private static double JaroWinkler<T>(ReadOnlySpan<T> a, ReadOnlySpan<T> b) where T : unmanaged, IEquatable<T>
    {
        if (a.Length == 0 || b.Length == 0) return 0;
        var jaro = a.Length <= WordBits && b.Length <= WordBits ? BitParallelJaro(a, b) : Jaro(a, b);
        if (jaro <= JaroWinklerBoostThreshold) return jaro;
        return jaro + CommonPrefixLength(a, b) * PrefixScale * (1 - jaro);
    }

    public const double JaroWinklerBoostThreshold = 0.7;
    private const int MaxPrefixLength = 4;
    private const double PrefixScale = 0.1;

    private static int CommonPrefixLength<T>(ReadOnlySpan<T> a, ReadOnlySpan<T> b) where T : unmanaged, IEquatable<T>
    {
        var prefix = 0;
        while (prefix < Math.Min(MaxPrefixLength, Math.Min(a.Length, b.Length)) && a[prefix].Equals(b[prefix])) prefix++;
        return prefix;
    }

    /// <summary>The same greedy matching as <see cref="Jaro"/>: "first unmatched equal in the window" is the lowest set bit of one AND.</summary>
    private static double BitParallelJaro<T>(ReadOnlySpan<T> a, ReadOnlySpan<T> b) where T : unmanaged, IEquatable<T>
    {
        var window = Math.Max(0, Math.Max(a.Length, b.Length) / 2 - 1);
        var positionsInB = new PositionsOf<T>(b, stackalloc T[b.Length], stackalloc ulong[b.Length]);
        var matchedA = 0UL;
        var matchedB = 0UL;
        for (var i = 0; i < a.Length; i++)
        {
            var match = FirstInWindow(positionsInB.Of(a[i]) & ~matchedB, Math.Max(0, i - window), Math.Min(b.Length, i + window + 1));
            matchedB |= match;
            matchedA |= match == 0 ? 0 : 1UL << i;
        }
        var matches = BitOperations.PopCount(matchedA);
        if (matches == 0) return 0;

        var transpositions = 0;
        var unreadB = matchedB;
        for (var unreadA = matchedA; unreadA != 0; unreadA &= unreadA - 1)
        {
            var i = BitOperations.TrailingZeroCount(unreadA);
            var k = BitOperations.TrailingZeroCount(unreadB);
            unreadB &= unreadB - 1;
            transpositions += a[i].Equals(b[k]) ? 0 : 1;
        }
        double m = matches;
        return (m / a.Length + m / b.Length + (m - transpositions / 2.0) / m) / 3;
    }

    // The lowest set bit of positions within [from, to), 0 when none or the window is empty.
    private static ulong FirstInWindow(ulong positions, int from, int to)
    {
        if (from >= to) return 0;
        var candidates = positions & Range(from, to);
        return candidates & (0 - candidates);
    }

    private static ulong Range(int from, int to) =>
        (to - from == WordBits ? ulong.MaxValue : (1UL << (to - from)) - 1) << from;

    private static double Jaro<T>(ReadOnlySpan<T> a, ReadOnlySpan<T> b) where T : unmanaged, IEquatable<T>
    {
        var window = Math.Max(0, Math.Max(a.Length, b.Length) / 2 - 1);
        var ma = new bool[a.Length];
        var mb = new bool[b.Length];
        var matches = 0;
        for (var i = 0; i < a.Length; i++)
        {
            ma[i] = MatchInWindow(a[i], b, mb, Math.Max(0, i - window), Math.Min(b.Length, i + window + 1));
            matches += ma[i] ? 1 : 0;
        }
        if (matches == 0) return 0;

        var transpositions = 0;
        var (at, k) = (NextMatched(ma, 0), NextMatched(mb, 0));
        while (at < a.Length)
        {
            transpositions += a[at].Equals(b[k]) ? 0 : 1;
            (at, k) = (NextMatched(ma, at + 1), NextMatched(mb, k + 1));
        }
        double m = matches;
        return (m / a.Length + m / b.Length + (m - transpositions / 2.0) / m) / 3;
    }

    // Marks the first unmatched equal of c in b[from..to), the greedy matching of Jaro.
    private static bool MatchInWindow<T>(T c, ReadOnlySpan<T> b, bool[] matchedB, int from, int to) where T : unmanaged, IEquatable<T>
    {
        var j = from;
        while (j < to && (matchedB[j] || !c.Equals(b[j]))) j++;
        if (j >= to) return false;
        matchedB[j] = true;
        return true;
    }

    private static int NextMatched(bool[] matched, int from)
    {
        while (from < matched.Length && !matched[from]) from++;
        return from;
    }

    // Any surrogate, paired or lone, sends the string through rune decoding, which reads a lone one as U+FFFD.
    private static bool HasSurrogates(string s) => s.AsSpan().ContainsAnyInRange('\uD800', '\uDFFF');

    private static ReadOnlySpan<int> CodePoints(string s, Span<int> buffer)
    {
        if (buffer.Length < s.Length) return s.EnumerateRunes().Select(r => r.Value).ToArray();
        var count = 0;
        foreach (var r in s.EnumerateRunes()) buffer[count++] = r.Value;
        return buffer[..count];
    }

    /// <summary>The "pattern match vector": a name has few distinct characters, so a short scan finds a mask.</summary>
    private readonly ref struct PositionsOf<T> where T : unmanaged, IEquatable<T>
    {
        private readonly Span<T> _characters;
        private readonly Span<ulong> _masks;
        private readonly int _count;

        public PositionsOf(ReadOnlySpan<T> s, Span<T> characters, Span<ulong> masks)
        {
            _characters = characters;
            _masks = masks;
            var count = 0;
            for (var i = 0; i < s.Length; i++) masks[Slot(s[i], characters, masks, ref count)] |= 1UL << i;
            _count = count;
        }

        // The character's slot, a new one with no positions yet the first time it is seen.
        private static int Slot(T c, Span<T> characters, Span<ulong> masks, ref int count)
        {
            var at = characters[..count].IndexOf(c);
            if (at >= 0) return at;
            characters[count] = c;
            masks[count] = 0;
            return count++;
        }

        public ulong Of(T character)
        {
            var at = _characters[.._count].IndexOf(character);
            return at < 0 ? 0 : _masks[at];
        }
    }
}

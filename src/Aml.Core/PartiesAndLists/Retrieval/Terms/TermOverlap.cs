using System.Numerics;

namespace Aml.Core.PartiesAndLists.Retrieval.Terms;

internal static class TermOverlap
{
    public static double Dice(int queryCount, int aliasCount, int shared) =>
        queryCount + aliasCount == 0 ? 0 : 2.0 * shared / (queryCount + aliasCount);

    public static ulong Signature(ReadOnlySpan<int> terms)
    {
        var signature = 0UL;
        foreach (var id in terms) signature |= 1UL << (id & 63);
        return signature;
    }

    /// <summary>The bitmap filter of Sandes et al. (2017) with the length filter of Bayardo et al. (2007).</summary>
    public static int MaxSharedCount(int queryCount, ulong querySignature, int aliasCount, ulong aliasSignature) =>
        Math.Min(Math.Min(queryCount, aliasCount), (queryCount + aliasCount - BitOperations.PopCount(querySignature ^ aliasSignature)) / 2);

    // One load per alias term, no hashing and no branchy merge.
    public static int SharedCount(ReadOnlySpan<bool> isQueryTerm, ReadOnlySpan<int> aliasTerms)
    {
        var shared = 0;
        foreach (var id in aliasTerms) shared += isQueryTerm[id] ? 1 : 0;
        return shared;
    }
}

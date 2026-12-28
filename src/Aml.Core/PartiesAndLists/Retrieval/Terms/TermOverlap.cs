using System.Numerics;

namespace Aml.Core.PartiesAndLists.Retrieval.Terms;

internal readonly record struct TermSet(int Count, ulong Signature);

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

    public static int MaxSharedCount(TermSet query, TermSet alias) =>
        Math.Min(Math.Min(query.Count, alias.Count), (query.Count + alias.Count - BitOperations.PopCount(query.Signature ^ alias.Signature)) / 2);

    public static int SharedCount(ReadOnlySpan<bool> isQueryTerm, ReadOnlySpan<int> aliasTerms)
    {
        var shared = 0;
        foreach (var id in aliasTerms) shared += isQueryTerm[id] ? 1 : 0;
        return shared;
    }
}

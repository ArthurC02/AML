using Aml.Core.PartiesAndLists.Retrieval.Pooling;
using Aml.Core.SharedKernel.Ids;

namespace Aml.Core.PartiesAndLists.Retrieval.Aliases;

/// <summary>Never changed after construction; shared by concurrent searches.</summary>
internal sealed class AliasProfiles
{
    private readonly int[] _profileOf;
    private readonly int[] _nameOrder;

    /// <param name="nameOrder">Each alias's rank by (name, Profile key), the tie-break of every ranking.</param>
    public AliasProfiles(IReadOnlyList<int> profileOf, int profileCount, IReadOnlyList<int> nameOrder)
    {
        if (nameOrder.Count != profileOf.Count) throw new ArgumentException("One name order rank per alias is required.", nameof(nameOrder));
        _profileOf = [.. profileOf];
        _nameOrder = [.. nameOrder];
        ProfileCount = profileCount;
        if (_profileOf.Any(p => p < 0 || p >= profileCount)) throw new ArgumentOutOfRangeException(nameof(profileOf));
    }

    /// <summary>Profiles numbered in the order their first alias comes.</summary>
    public static AliasProfiles Of(Alias[] aliases)
    {
        var (profileOf, profileCount) = ProfileNumbers(aliases);
        return new AliasProfiles(profileOf, profileCount, NameOrder(aliases));
    }

    private static (int[] ProfileOf, int Count) ProfileNumbers(Alias[] aliases)
    {
        var numbers = new Dictionary<ProfileKey, int>();
        var profileOf = aliases.Select(a => numbers.TryGetValue(a.ProfileKey, out var n) ? n : numbers[a.ProfileKey] = numbers.Count).ToArray();
        return (profileOf, numbers.Count);
    }

    private static int[] NameOrder(Alias[] aliases)
    {
        var byName = Enumerable.Range(0, aliases.Length)
            .OrderBy(i => aliases[i].Name, StringComparer.Ordinal).ThenBy(i => aliases[i].ProfileKey).ToArray();
        var order = new int[aliases.Length];
        for (var rank = 0; rank < byName.Length; rank++) order[byName[rank]] = rank;
        return order;
    }

    public int ProfileCount { get; }

    public int ProfileOf(int alias) => _profileOf[alias];

    public bool NamedBefore(int x, int y) => _nameOrder[x] < _nameOrder[y];

    /// <summary>One alias per Profile (its best) at or above <paramref name="floor"/>, written to the front of <paramref name="ranked"/>.</summary>
    public int BestAliasPerProfile(PooledArray<int> reached, int reachedCount, PooledArray<double> scores, double floor, Span<int> ranked)
    {
        using var bestOf = new PooledArray<int>(ProfileCount);
        using var winners = new PooledArray<int>(ProfileCount);
        var best = bestOf.Span;
        var winner = winners.Span;
        var reachedSpan = reached.Span[..reachedCount];
        var scoreSpan = scores.Span[..reachedCount];
        best.Fill(-1);
        var count = 0;
        for (var i = 0; i < reachedSpan.Length; i++) count = Offer(i, floor, scoreSpan, reachedSpan, best, winner, count);
        var order = winner[..count];
        for (var w = 0; w < order.Length; w++) order[w] = best[order[w]];
        SortByScoreThenName(order, scoreSpan, reachedSpan);
        for (var w = 0; w < order.Length; w++) ranked[w] = reachedSpan[order[w]];
        return count;
    }

    // The first scoring alias of a Profile makes it a winner; a later one replaces its best only when it ranks before it.
    private int Offer(int i, double floor, ReadOnlySpan<double> scores, ReadOnlySpan<int> reached, Span<int> best, Span<int> winner, int count)
    {
        var score = scores[i];
        if (!(score > 0 && score >= floor)) return count;
        var p = _profileOf[reached[i]];
        if (best[p] < 0) winner[count++] = p;
        if (best[p] < 0 || Before(scores, reached, i, best[p])) best[p] = i;
        return count;
    }

    private bool Before(ReadOnlySpan<double> scores, ReadOnlySpan<int> reached, int i, int j) =>
        scores[i] > scores[j] || (scores[i] == scores[j] && NamedBefore(reached[i], reached[j]));

    // Two primitive key sorts instead of one through a comparer; name order is distinct, so the order equals Before.
    private void SortByScoreThenName(Span<int> order, ReadOnlySpan<double> scores, ReadOnlySpan<int> reached)
    {
        using var keyBuffer = new PooledArray<double>(order.Length);
        using var nameBuffer = new PooledArray<int>(order.Length);
        var byScore = keyBuffer.Span;
        for (var w = 0; w < order.Length; w++) byScore[w] = -scores[order[w]];
        byScore.Sort(order);
        var byName = nameBuffer.Span;
        for (var start = 0; start < order.Length;) start = SortTieByName(start, order, byScore, byName, reached);
    }

    /// <returns>Where the next run of equal scores starts.</returns>
    private int SortTieByName(int start, Span<int> order, ReadOnlySpan<double> byScore, Span<int> byName, ReadOnlySpan<int> reached)
    {
        var end = start + 1;
        while (end < order.Length && byScore[end] == byScore[start]) end++;
        if (end - start == 1) return end;
        for (var w = start; w < end; w++) byName[w] = _nameOrder[reached[order[w]]];
        byName[start..end].Sort(order[start..end]);
        return end;
    }
}

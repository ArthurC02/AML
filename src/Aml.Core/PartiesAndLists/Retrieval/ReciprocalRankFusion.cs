using Aml.Core.PartiesAndLists.Retrieval.Aliases;
using Aml.Core.PartiesAndLists.Retrieval.Pooling;

namespace Aml.Core.PartiesAndLists.Retrieval;

/// <summary>The alias and route of its best rank, and its fused score.</summary>
internal readonly record struct FusedProfile(int Alias, int Route, double Score);

/// <summary>Named by the route and alias of its best rank, the earlier route on a tie: add routes in order.</summary>
internal sealed class ReciprocalRankFusion : IDisposable
{
    // ponytail: the literature default; tune from Recall@K on labelled data.
    private const double K = 60;

    private readonly AliasProfiles _aliasProfiles;
    private readonly PooledArray<double> _score;
    private readonly PooledArray<int> _bestRank;
    private readonly PooledArray<int> _route;
    private readonly PooledArray<int> _matchedAlias;
    private readonly PooledArray<int> _present;

    public int Count { get; private set; }

    public ReadOnlySpan<int> Profiles => _present.Span[..Count];

    public ReciprocalRankFusion(AliasProfiles aliasProfiles)
    {
        _aliasProfiles = aliasProfiles;
        var profiles = aliasProfiles.ProfileCount;
        // 0 marks a Profile no route has ranked yet.
        _bestRank = new PooledArray<int>(profiles, clear: true);
        _score = new PooledArray<double>(profiles);
        _route = new PooledArray<int>(profiles);
        _matchedAlias = new PooledArray<int>(profiles);
        _present = new PooledArray<int>(profiles);
    }

    /// <summary>Alias positions best first, one alias per Profile.</summary>
    public void AddRanking(ReadOnlySpan<int> aliases, int route)
    {
        for (var i = 0; i < aliases.Length; i++) Add(aliases[i], rank: i + 1, route);
    }

    private void Add(int alias, int rank, int route)
    {
        var p = _aliasProfiles.ProfileOf(alias);
        if (_bestRank[p] == 0)
        {
            _present[Count++] = p;
            _score[p] = 0;
            _bestRank[p] = int.MaxValue;
        }
        _score[p] += 1 / (K + rank);
        if (rank < _bestRank[p])
        {
            _bestRank[p] = rank;
            _route[p] = route;
            _matchedAlias[p] = alias;
        }
    }

    public List<FusedProfile> Best(int take)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(take);
        if (take == 0) return [];
        // A bounded heap whose root is the worst kept: O(n log take), not a sort of every fused Profile.
        var worstFirst = Comparer<int>.Create((x, y) => _score[x] != _score[y] ? _score[x].CompareTo(_score[y])
            : _aliasProfiles.NamedBefore(_matchedAlias[x], _matchedAlias[y]) ? 1
            : _aliasProfiles.NamedBefore(_matchedAlias[y], _matchedAlias[x]) ? -1 : 0);
        var kept = new PriorityQueue<int, int>(Math.Min(take, Count) + 1, worstFirst);
        foreach (var p in _present.Span[..Count]) Offer(kept, worstFirst, take, p);
        var best = new List<FusedProfile>(kept.Count);
        while (kept.Count > 0)
        {
            var p = kept.Dequeue();
            best.Add(new FusedProfile(_matchedAlias[p], _route[p], _score[p]));
        }
        best.Reverse();
        return best;
    }

    private static void Offer(PriorityQueue<int, int> kept, Comparer<int> worstFirst, int take, int profile)
    {
        if (kept.Count < take) kept.Enqueue(profile, profile);
        else if (worstFirst.Compare(profile, kept.Peek()) > 0) kept.EnqueueDequeue(profile, profile);
    }

    public void Dispose()
    {
        _score.Dispose();
        _bestRank.Dispose();
        _route.Dispose();
        _matchedAlias.Dispose();
        _present.Dispose();
    }
}

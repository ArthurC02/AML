using Aml.Core.PartiesAndLists.Retrieval.Aliases;
using Aml.Core.SharedKernel;

namespace Aml.Core.PartiesAndLists.Retrieval;

internal readonly record struct FusedProfile(int Alias, int Route, double Score);

internal sealed class ReciprocalRankFusion : IDisposable
{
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
        _bestRank = new PooledArray<int>(profiles, clear: true);
        _score = new PooledArray<double>(profiles);
        _route = new PooledArray<int>(profiles);
        _matchedAlias = new PooledArray<int>(profiles);
        _present = new PooledArray<int>(profiles);
    }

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
        var kept = new PriorityQueue<int, int>(Math.Min(take, Count) + 1, Comparer<int>.Create(WorstFirst));
        foreach (var p in _present.Span[..Count]) Offer(kept, take, p);
        var best = new List<FusedProfile>(kept.Count);
        while (kept.Count > 0)
        {
            var p = kept.Dequeue();
            best.Add(new FusedProfile(_matchedAlias[p], _route[p], _score[p]));
        }
        best.Reverse();
        return best;
    }

    private int WorstFirst(int x, int y)
    {
        if (_score[x] != _score[y]) return _score[x].CompareTo(_score[y]);
        if (_aliasProfiles.NamedBefore(_matchedAlias[x], _matchedAlias[y])) return 1;
        return _aliasProfiles.NamedBefore(_matchedAlias[y], _matchedAlias[x]) ? -1 : 0;
    }

    private static void Offer(PriorityQueue<int, int> kept, int take, int profile)
    {
        if (kept.Count < take) kept.Enqueue(profile, profile);
        else if (kept.Comparer.Compare(profile, kept.Peek()) > 0) kept.EnqueueDequeue(profile, profile);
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

using Aml.Core.SharedKernel;
using Aml.Core.SharedKernel.Ids;

namespace Aml.Core.PartiesAndLists.Retrieval.Aliases;

internal sealed class AliasProfiles
{
    private readonly int[] _profileOf;
    private readonly int[] _nameOrder;

    public AliasProfiles(Alias[] aliases)
    {
        var numbers = new Dictionary<ProfileKey, int>();
        Aliases = aliases;
        _profileOf = [.. aliases.Select(a => numbers.TryGetValue(a.ProfileKey, out var n) ? n : numbers[a.ProfileKey] = numbers.Count)];
        _nameOrder = NameOrder(aliases);
        ProfileCount = numbers.Count;
    }

    private static int[] NameOrder(Alias[] aliases)
    {
        var byName = Enumerable.Range(0, aliases.Length)
            .OrderBy(i => aliases[i].Name, StringComparer.Ordinal).ThenBy(i => aliases[i].ProfileKey).ToArray();
        var order = new int[aliases.Length];
        for (var rank = 0; rank < byName.Length; rank++) order[byName[rank]] = rank;
        return order;
    }

    public Alias[] Aliases { get; }

    public int ProfileCount { get; }

    public int ProfileOf(int alias) => _profileOf[alias];

    public bool NamedBefore(int x, int y) => _nameOrder[x] < _nameOrder[y];

    public int BestAliasPerProfile(ScoredAliases scored, Span<int> ranked)
    {
        using var bestOf = new PooledArray<int>(ProfileCount);
        using var profiles = new PooledArray<int>(ProfileCount);
        var winners = new Winners(bestOf.Span, profiles.Span);
        for (var i = 0; i < scored.Aliases.Length; i++) Offer(scored, i, ref winners);
        var order = winners.Positions();
        SortByScoreThenName(order, scored);
        for (var w = 0; w < order.Length; w++) ranked[w] = scored.Aliases[order[w]];
        return order.Length;
    }

    private void Offer(in ScoredAliases scored, int i, ref Winners winners)
    {
        if (!scored.Counts(i)) return;
        var p = _profileOf[scored.Aliases[i]];
        if (winners.IsNew(p) || Before(scored, i, winners.PositionOf(p))) winners.Take(p, i);
    }

    private bool Before(in ScoredAliases scored, int i, int j) =>
        scored.Scores[i] > scored.Scores[j] || (scored.Scores[i] == scored.Scores[j] && NamedBefore(scored.Aliases[i], scored.Aliases[j]));

    private void SortByScoreThenName(Span<int> order, in ScoredAliases scored)
    {
        using var keyBuffer = new PooledArray<double>(order.Length);
        using var nameBuffer = new PooledArray<int>(order.Length);
        var byScore = keyBuffer.Span;
        var byName = nameBuffer.Span;
        for (var w = 0; w < order.Length; w++) byScore[w] = -scored.Scores[order[w]];
        byScore.Sort(order);
        for (int start = 0, end; start < order.Length; start = end)
        {
            end = TieEnd(byScore, start);
            SortByName(order[start..end], byName[start..end], scored.Aliases);
        }
    }

    private static int TieEnd(ReadOnlySpan<double> byScore, int start)
    {
        var end = start + 1;
        while (end < byScore.Length && byScore[end] == byScore[start]) end++;
        return end;
    }

    private void SortByName(Span<int> tie, Span<int> names, ReadOnlySpan<int> aliases)
    {
        if (tie.Length == 1) return;
        for (var w = 0; w < tie.Length; w++) names[w] = _nameOrder[aliases[tie[w]]];
        names.Sort(tie);
    }

    private ref struct Winners
    {
        private readonly Span<int> _best;
        private readonly Span<int> _profiles;
        private int _count;

        public Winners(Span<int> best, Span<int> profiles)
        {
            best.Fill(-1);
            _best = best;
            _profiles = profiles;
        }

        public readonly bool IsNew(int profile) => _best[profile] < 0;

        public readonly int PositionOf(int profile) => _best[profile];

        public void Take(int profile, int position)
        {
            if (IsNew(profile)) _profiles[_count++] = profile;
            _best[profile] = position;
        }

        public readonly Span<int> Positions()
        {
            var positions = _profiles[.._count];
            foreach (ref var at in positions) at = _best[at];
            return positions;
        }
    }
}

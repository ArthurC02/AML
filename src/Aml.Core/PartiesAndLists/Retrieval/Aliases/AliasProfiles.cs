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

        using var keyBuffer = new PooledArray<double>(order.Length);
        using var nameBuffer = new PooledArray<int>(order.Length);
        var byScore = keyBuffer.Span;
        for (var w = 0; w < order.Length; w++) byScore[w] = -scored.Scores[order[w]];
        byScore.Sort(order);
        for (int start = 0, end; start < order.Length; start = end)
        {
            end = TieEnd(byScore, start);
            SortByName(order[start..end], nameBuffer.Span[start..end], scored.Aliases);
        }
        for (var w = 0; w < order.Length; w++) ranked[w] = scored.Aliases[order[w]];
        return order.Length;
    }

    private void Offer(in ScoredAliases scored, int i, ref Winners winners)
    {
        var score = scored.Scores[i];
        if (!(score > 0 && score >= scored.Floor)) return;
        var p = _profileOf[scored.Aliases[i]];
        var held = winners.Best[p];
        if (held < 0) winners.Profiles[winners.Count++] = p;
        else if (score < scored.Scores[held] || (score == scored.Scores[held] && !NamedBefore(scored.Aliases[i], scored.Aliases[held]))) return;
        winners.Best[p] = i;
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
        public Winners(Span<int> best, Span<int> profiles)
        {
            best.Fill(-1);
            Best = best;
            Profiles = profiles;
        }

        public readonly Span<int> Best { get; }

        public readonly Span<int> Profiles { get; }

        public int Count { get; set; }

        public readonly Span<int> Positions()
        {
            var positions = Profiles[..Count];
            foreach (ref var at in positions) at = Best[at];
            return positions;
        }
    }
}

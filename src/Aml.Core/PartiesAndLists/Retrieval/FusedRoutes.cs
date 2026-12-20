using Aml.Core.PartiesAndLists.Retrieval.Aliases;
using Aml.Core.PartiesAndLists.Retrieval.Pooling;
using Aml.Core.PartiesAndLists.Retrieval.Terms;

namespace Aml.Core.PartiesAndLists.Retrieval;

/// <summary>BM25 and n-gram Dice, each on its own scale, fused by reciprocal rank (identity-adjudication.md#retrieval-modes).</summary>
internal sealed class FusedRoutes
{
    // Below this many reached aliases, parallel scoring costs more than it saves.
    private const int MinAliasesForParallelScoring = 4096;

    // Fusion order: on equal rank the earlier route names the match.
    private static readonly string[] RouteNames = [ProfileIndex.Bm25, ProfileIndex.NGram];

    private readonly Alias[] _aliases;
    private readonly AliasProfiles _aliasProfiles;
    private readonly Bm25Scorer _bm25;
    // ponytail: a very common term (a frequent surname) reaches a large share of the list; add WAND / MaxScore pruning when
    // list-scale latency demands it.
    private readonly TermPostings _tokens;
    private readonly TermPostings _grams;

    public FusedRoutes(TermPostings tokens, TermPostings grams, Alias[] aliases, AliasProfiles aliasProfiles)
    {
        (_tokens, _grams, _aliases, _aliasProfiles) = (tokens, grams, aliases, aliasProfiles);
        _bm25 = new Bm25Scorer(_tokens, _aliases.Length, AverageTokenCount(cjk: false), AverageTokenCount(cjk: true));
    }

    private double AverageTokenCount(bool cjk) =>
        _aliases.Where(a => a.Cjk == cjk).Select(a => (double)a.TokenIds.Length).DefaultIfEmpty(1).Average();

    /// <summary>Ranked per name and merged by each Profile's best fused score; every fused Profile is added to <paramref name="fusedProfiles"/>.</summary>
    public List<RetrievedCandidate> Best(IEnumerable<string> queries, HashSet<int> tiered, int take, HashSet<int> fusedProfiles) =>
        queries.SelectMany(q => TopFusedProfiles(q, tiered, take, fusedProfiles))
            .GroupBy(f => _aliasProfiles.ProfileOf(f.Alias))
            .Select(g => g.OrderByDescending(f => f.Score).ThenBy(f => _aliases[f.Alias].Name, StringComparer.Ordinal).First())
            .OrderByDescending(f => f.Score).ThenBy(f => _aliases[f.Alias].Name, StringComparer.Ordinal)
            .ThenBy(f => _aliases[f.Alias].ProfileKey)
            .Take(take).Select(Candidate).ToList();

    private List<FusedProfile> TopFusedProfiles(string name, HashSet<int> tiered, int take, HashSet<int> fusedProfiles)
    {
        using var query = new Query(this, name);
        using var reached = new PooledArray<int>(_aliases.Length);
        var reachedCount = CollectReached(query, tiered, reached);
        var parallel = reachedCount >= MinAliasesForParallelScoring;

        using var bm25 = new PooledArray<double>(reachedCount);
        using var nGram = new PooledArray<double>(reachedCount);
        // Pure functions of the query and one immutable alias: safe in parallel.
        ForEachIndex(reachedCount, parallel, i =>
        {
            var a = _aliases[reached[i]];
            bm25[i] = query.Bm25.Score(a.TokenIds, a.Cjk);
            nGram[i] = NGramDice(query, a);
        });

        using var bm25Ranked = new PooledArray<int>(_aliasProfiles.ProfileCount);
        using var nGramRanked = new PooledArray<int>(_aliasProfiles.ProfileCount);
        (PooledArray<double> Scores, double Floor, PooledArray<int> Ranked)[] routes =
            [(bm25, 0, bm25Ranked), (nGram, query.NGramFloor, nGramRanked)];
        var rankedCount = new int[routes.Length];
        ForEachIndex(routes.Length, parallel, r =>
            rankedCount[r] = _aliasProfiles.BestAliasPerProfile(reached, reachedCount, routes[r].Scores, routes[r].Floor, routes[r].Ranked.Span));

        using var fusion = new ReciprocalRankFusion(_aliasProfiles);
        for (var r = 0; r < routes.Length; r++) fusion.AddRanking(routes[r].Ranked.Span[..rankedCount[r]], route: r);
        foreach (var p in fusion.Profiles) fusedProfiles.Add(p);
        return fusion.Best(take);
    }

    // The bound only skips counting, never changes a result: a score below the floor is dropped either way.
    private static double NGramDice(Query query, Alias a)
    {
        var mostShared = TermOverlap.MaxSharedCount(query.GramCount, query.GramSignature, a.GramIds.Length, a.GramSignature);
        if (TermOverlap.Dice(query.GramCount, a.GramIds.Length, mostShared) < query.NGramFloor) return 0;
        return TermOverlap.Dice(query.GramCount, a.GramIds.Length, TermOverlap.SharedCount(query.IsGram.Span, a.GramIds));
    }

    // Terms no alias holds match nothing but still count in GramCount, the query's side of the Dice ratio.
    private sealed class Query : IDisposable
    {
        public Bm25Scorer.Query Bm25 { get; }
        public IReadOnlyList<int> TokenIds => Bm25.TokenIds;
        public int[] GramIds { get; }
        public int GramCount { get; }
        public ulong GramSignature { get; }
        public PooledArray<bool> IsGram { get; }
        public double NGramFloor { get; }

        public Query(FusedRoutes routes, string name)
        {
            var key = NameTerms.Key(name);
            var tokens = NameTerms.Tokens(name).Distinct().ToArray();
            var grams = NameTerms.Grams(key);
            Bm25 = routes._bm25.For(tokens);
            GramIds = routes._grams.KnownIds(grams);
            GramCount = grams.Count;
            GramSignature = TermOverlap.Signature(GramIds);
            IsGram = Flags(routes._grams.TermCount, GramIds);
            NGramFloor = NameTerms.IsCjk(key) ? ProfileIndex.NGramFloorCjk : ProfileIndex.NGramFloorLatin;
        }

        private static PooledArray<bool> Flags(int termCount, int[] ids)
        {
            var flags = new PooledArray<bool>(termCount, clear: true);
            foreach (var id in ids) flags[id] = true;
            return flags;
        }

        public void Dispose() => IsGram.Dispose();
    }

    private RetrievedCandidate Candidate(FusedProfile fused)
    {
        var a = _aliases[fused.Alias];
        return new RetrievedCandidate(a.ProfileKey.Id, a.ProfileKey, a.Name, RouteNames[fused.Route], fused.Score, RetrievalMode.IndexSearch);
    }

    // Scoring only the posted aliases loses nothing: every route scores 0 on an alias sharing no term.
    private int CollectReached(Query query, HashSet<int> tiered, PooledArray<int> reached)
    {
        using var seen = new PooledArray<bool>(_aliases.Length, clear: true);
        var reach = new ReachedAliases(seen.Span, reached.Span, tiered, _aliasProfiles);
        reach.Add(_tokens, query.TokenIds);
        reach.Add(_grams, query.GramIds);
        return reach.Count;
    }

    private static void ForEachIndex(int count, bool parallel, Action<int> body)
    {
        if (parallel)
        {
            Parallel.For(0, count, body);
            return;
        }
        for (var i = 0; i < count; i++) body(i);
    }
}

using Aml.Core.PartiesAndLists.Retrieval.Aliases;
using Aml.Core.PartiesAndLists.Retrieval.Terms;
using Aml.Core.SharedKernel;
using Aml.Core.SharedKernel.Normalization.NameForms;

namespace Aml.Core.PartiesAndLists.Retrieval;

internal sealed class FusedRoutes
{
    private const int MinAliasesForParallelScoring = 4096;

    private static readonly string[] RouteNames = [ProfileIndex.Bm25, ProfileIndex.NGram];

    private readonly Alias[] _aliases;
    private readonly AliasProfiles _aliasProfiles;
    private readonly Bm25Scorer _bm25;
    private readonly TermPostings _tokens;
    private readonly TermPostings _grams;

    public FusedRoutes(TermPostings tokens, TermPostings grams, AliasProfiles aliasProfiles)
    {
        (_tokens, _grams, _aliases, _aliasProfiles) = (tokens, grams, aliasProfiles.Aliases, aliasProfiles);
        _bm25 = new Bm25Scorer(_tokens, _aliases);
    }

    public (List<RetrievedProfile> Best, int Matched) Search(string name, HashSet<int> tiered, int take)
    {
        using var fusion = Fuse(name, tiered);
        return (fusion.Best(take).ConvertAll(Candidate), fusion.Count);
    }

    private ReciprocalRankFusion Fuse(string name, HashSet<int> tiered)
    {
        using var query = new Query(this, name);
        using var reached = Reached(query, tiered);
        var parallel = reached.Count >= MinAliasesForParallelScoring;

        using var bm25 = new Route(reached.Count, _aliasProfiles.ProfileCount, floor: 0);
        using var nGram = new Route(reached.Count, _aliasProfiles.ProfileCount, query.NGramFloor);
        var (at, bm25Scores, nGramScores) = (reached.Aliases, bm25.Scores, nGram.Scores);
        ForEachIndex(reached.Count, parallel, i =>
        {
            var a = _aliases[at[i]];
            bm25Scores[i] = query.Bm25.Score(a.TokenIds, a.Cjk);
            nGramScores[i] = NGramDice(query, a);
        });

        Route[] routes = [bm25, nGram];
        ForEachIndex(routes.Length, parallel, r => routes[r].Count =
            _aliasProfiles.BestAliasPerProfile(new(at.Span[..reached.Count], routes[r].Scores.Span, routes[r].Floor), routes[r].Ranked.Span));
        var fusion = new ReciprocalRankFusion(_aliasProfiles);
        for (var r = 0; r < routes.Length; r++) fusion.AddRanking(routes[r].Ranked.Span[..routes[r].Count], route: r);
        return fusion;
    }

    private static double NGramDice(Query query, Alias a)
    {
        var mostShared = TermOverlap.MaxSharedCount(query.Grams, a.Grams);
        if (TermOverlap.Dice(query.Grams.Count, a.GramIds.Length, mostShared) < query.NGramFloor) return 0;
        return TermOverlap.Dice(query.Grams.Count, a.GramIds.Length, TermOverlap.SharedCount(query.IsGram.Span, a.GramIds));
    }

    private sealed class Route(int aliases, int profiles, double floor) : IDisposable
    {
        public PooledArray<double> Scores { get; } = new(aliases);

        public PooledArray<int> Ranked { get; } = new(profiles);

        public int Count { get; set; }

        public double Floor { get; } = floor;

        public void Dispose()
        {
            Scores.Dispose();
            Ranked.Dispose();
        }
    }

    private sealed class Query : IDisposable
    {
        public Bm25Scorer.Query Bm25 { get; }
        public IReadOnlyList<int> TokenIds => Bm25.TokenIds;
        public int[] GramIds { get; }
        public TermSet Grams { get; }
        public PooledArray<bool> IsGram { get; }
        public double NGramFloor { get; }

        public Query(FusedRoutes routes, string name)
        {
            var key = NameComparison.NameKey(name, foldVariants: true);
            var tokens = NameTerms.Tokens(name).Distinct().ToArray();
            var grams = NameTerms.Grams(key);
            Bm25 = routes._bm25.For(tokens);
            GramIds = routes._grams.KnownIds(grams);
            Grams = new(grams.Count, TermOverlap.Signature(GramIds));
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

    private RetrievedProfile Candidate(FusedProfile fused)
    {
        var a = _aliases[fused.Alias];
        return new RetrievedProfile(a.ProfileKey.Id, a.ProfileKey, a.Name, RouteNames[fused.Route], Score: fused.Score);
    }

    private ReachedAliases Reached(Query query, HashSet<int> tiered)
    {
        var reached = new ReachedAliases(_aliasProfiles, tiered);
        reached.Add(_tokens, query.TokenIds);
        reached.Add(_grams, query.GramIds);
        return reached;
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

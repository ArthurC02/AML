using Aml.Core.PartiesAndLists.Retrieval.Aliases;
using Aml.Core.PartiesAndLists.Retrieval.Terms;
using Aml.Core.SharedKernel;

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
        _bm25 = new Bm25Scorer(_tokens, _aliases.Length, new(Latin: AverageTokenCount(cjk: false), Cjk: AverageTokenCount(cjk: true)));
    }

    private double AverageTokenCount(bool cjk) =>
        _aliases.Where(a => a.Cjk == cjk).Select(a => (double)a.TokenIds.Length).DefaultIfEmpty(1).Average();

    public (List<RetrievedCandidate> Candidates, int FusedProfiles) Best(IEnumerable<string> queries, HashSet<int> tiered, int take)
    {
        var fusedProfiles = new HashSet<int>();
        var candidates = queries.SelectMany(q =>
            {
                using var fusion = Fuse(q, tiered);
                foreach (var p in fusion.Profiles) fusedProfiles.Add(p);
                return fusion.Best(take);
            })
            .GroupBy(f => _aliasProfiles.ProfileOf(f.Alias))
            .Select(g => g.OrderByDescending(f => f.Score).ThenBy(f => _aliases[f.Alias].Name, StringComparer.Ordinal).First())
            .OrderByDescending(f => f.Score).ThenBy(f => _aliases[f.Alias].Name, StringComparer.Ordinal)
            .ThenBy(f => _aliases[f.Alias].ProfileKey)
            .Take(take).Select(Candidate).ToList();
        return (candidates, fusedProfiles.Count);
    }

    private ReciprocalRankFusion Fuse(string name, HashSet<int> tiered)
    {
        using var query = new Query(this, name);
        using var reached = Reached(query, tiered);
        var parallel = reached.Count >= MinAliasesForParallelScoring;

        using var bm25 = new Route(_aliasProfiles, reached, floor: 0);
        using var nGram = new Route(_aliasProfiles, reached, query.NGramFloor);
        var (at, bm25Scores, nGramScores) = (reached.Aliases, bm25.Scores, nGram.Scores);
        ForEachIndex(reached.Count, parallel, i =>
        {
            var a = _aliases[at[i]];
            bm25Scores[i] = query.Bm25.Score(a.TokenIds, a.Cjk);
            nGramScores[i] = NGramDice(query, a);
        });

        Route[] routes = [bm25, nGram];
        ForEachIndex(routes.Length, parallel, r => routes[r].Rank());
        var fusion = new ReciprocalRankFusion(_aliasProfiles);
        for (var r = 0; r < routes.Length; r++) fusion.AddRanking(routes[r].Ranked, route: r);
        return fusion;
    }

    private static double NGramDice(Query query, Alias a)
    {
        var mostShared = TermOverlap.MaxSharedCount(query.Grams, a.Grams);
        if (TermOverlap.Dice(query.Grams.Count, a.GramIds.Length, mostShared) < query.NGramFloor) return 0;
        return TermOverlap.Dice(query.Grams.Count, a.GramIds.Length, TermOverlap.SharedCount(query.IsGram.Span, a.GramIds));
    }

    private sealed class Route(AliasProfiles profiles, ReachedAliases reached, double floor) : IDisposable
    {
        private readonly PooledArray<int> _ranked = new(profiles.ProfileCount);
        private int _count;

        public PooledArray<double> Scores { get; } = new(reached.Count);

        public ReadOnlySpan<int> Ranked => _ranked.Span[.._count];

        public void Rank() => _count = profiles.BestAliasPerProfile(new(reached.Aliases.Span[..reached.Count], Scores.Span, floor), _ranked.Span);

        public void Dispose()
        {
            Scores.Dispose();
            _ranked.Dispose();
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
            var key = NameTerms.Key(name);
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

    private RetrievedCandidate Candidate(FusedProfile fused)
    {
        var a = _aliases[fused.Alias];
        return new RetrievedCandidate(a.ProfileKey.Id, a.ProfileKey, a.Name, RouteNames[fused.Route], fused.Score, RetrievalMode.IndexSearch);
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

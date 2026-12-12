using System.Collections.Frozen;
using Aml.Core.SharedKernel;
using Aml.Core.SharedKernel.Normalization;

namespace Aml.Core.PartiesAndLists.Retrieval;

/// <summary>How a candidate reached the Case (identity-adjudication.md#retrieval-modes).</summary>
public enum RetrievalMode { DirectReference, ControlledSet, IndexSearch, SourcePage, SourceSearch }

/// <summary>The score only ranks: never an identity probability, never evidence (docs/decisions.md#identity-and-identification).</summary>
public sealed record RetrievedCandidate(string ProfileId, ProfileKey ProfileKey, string MatchedName, string Route, double Score, RetrievalMode Mode, bool Truncated = false);

/// <summary>The exact and Pinyin reading tiers are never cut; BM25 and n-gram Dice rank the rest. Counted by Profile, not alias.</summary>
public sealed class ProfileIndex
{
    public const string ExactAlias = "EXACT_ALIAS";
    public const string Bm25 = "BM25";
    public const string NGram = "NGRAM";
    public const string Reading = "READING";
    public const string Document = "DOCUMENT";
    public const string OrganisationStem = "ORG_STEM";

    // ponytail: the n-gram floors are starting values; tune from Recall@K on labelled data.
    // Lower for Chinese, so a two- or three-character name with one differing character still passes.
    public const double NGramFloorCjk = 0.3;
    private const double LatinJaccardFloor = 0.3;
    public const double NGramFloorLatin = 2 * LatinJaccardFloor / (1 + LatinJaccardFloor);

    // Below this many reached aliases, parallel scoring costs more than it saves.
    private const int MinAliasesForParallelScoring = 4096;

    // Fusion order: on equal rank the earlier route names the match.
    private static readonly string[] RouteNames = [Bm25, NGram];

    private sealed record AliasTerms(ProfileKey ProfileKey, string Name, string Key, bool Cjk, string[] Tokens, string[] Grams, string[] ReadingKeys, string[] ExactKeys);

    // Tokens with repeats (term frequency), grams distinct; reading keys are only posted, the reading tier needs no score.
    private sealed record Alias(ProfileKey ProfileKey, string Name, string Key, bool Cjk, int[] TokenIds, int[] GramIds)
    {
        public ulong GramSignature { get; } = TermOverlap.Signature(GramIds);
    }

    // Built once and never changed: concurrent searches share it without locks.
    private readonly Alias[] _aliases;
    private readonly AliasProfiles _aliasProfiles;
    private readonly Bm25Scorer _bm25;
    private readonly FrozenDictionary<string, int[]> _aliasPositionsByKey;
    // ponytail: a very common term (a frequent surname) reaches a large share of the list; add WAND / MaxScore pruning when
    // list-scale latency demands it.
    private readonly TermPostings _tokens;
    private readonly TermPostings _grams;
    private readonly TermPostings _readings;
    private readonly FrozenDictionary<string, (ProfileKey ProfileKey, string Name)[]> _profilesByDocumentKey;
    private readonly FrozenDictionary<string, (ProfileKey ProfileKey, string Name)[]> _organisationsByStem;

    /// <param name="profiles">A ProfileKey given twice keeps its last Profile only.</param>
    public ProfileIndex(IEnumerable<SourceProfile> profiles)
    {
        var unique = profiles.GroupBy(p => p.ProfileKey).Select(g => g.Last()).ToList();
        var terms = unique
            .SelectMany(p => p.Names.Distinct().Select(name => (p.ProfileKey, Name: name)))
            .AsParallel().AsOrdered()
            .Select(x => TermsOf(x.ProfileKey, x.Name))
            .OfType<AliasTerms>()
            .ToArray();
        _tokens = new TermPostings([.. terms.Select(t => t.Tokens)], out var tokenIds);
        _grams = new TermPostings([.. terms.Select(t => t.Grams)], out var gramIds);
        _readings = new TermPostings([.. terms.Select(t => t.ReadingKeys)], out _);
        _aliases = [.. terms.Select((t, i) => new Alias(t.ProfileKey, t.Name, t.Key, t.Cjk, tokenIds[i], gramIds[i]))];
        var (profileOf, profileCount) = ProfileNumbers(_aliases);
        _aliasProfiles = new AliasProfiles(profileOf, profileCount, NameOrder(_aliases));
        _aliasPositionsByKey = ExactKeyPostings(terms);
        _bm25 = new Bm25Scorer(_tokens, _aliases.Length, AverageTokenCount(cjk: false), AverageTokenCount(cjk: true));
        _profilesByDocumentKey = unique
            .SelectMany(p => (p.Documents ?? []).Select(d => (Key: d.DocumentKey(), p.ProfileKey, Name: p.Names.Count > 0 ? p.Names[0] : "")))
            .Where(x => x.Key is not null).Distinct()
            .GroupBy(x => x.Key!, StringComparer.Ordinal)
            .ToFrozenDictionary(g => g.Key, g => g.Select(x => (x.ProfileKey, x.Name)).OrderBy(x => x.ProfileKey).ToArray(), StringComparer.Ordinal);
        _organisationsByStem = unique.Where(p => p.IsOrganisationRecord)
            .SelectMany(p => p.Names.Distinct().Select(name => (Stem: OrganisationNames.Stem(name), p.ProfileKey, Name: name)))
            .Where(x => x.Stem is { Length: >= OrganisationNameWords.ShortStemBelow })
            .GroupBy(x => x.Stem!, StringComparer.Ordinal)
            .ToFrozenDictionary(g => g.Key, g => g.Select(x => (x.ProfileKey, x.Name)).OrderBy(x => x.Name, StringComparer.Ordinal).ThenBy(x => x.ProfileKey).ToArray(),
                StringComparer.Ordinal);
    }

    private static AliasTerms? TermsOf(ProfileKey profileKey, string name)
    {
        var key = NameTerms.Key(name);
        var punctuationOnly = key.Length == 0 || !NameComparison.IsName(name);
        return punctuationOnly ? null
            : new AliasTerms(profileKey, name, key, NameTerms.IsCjk(key), NameTerms.Tokens(name), [.. NameTerms.Grams(key)], [.. TierReadingKeys(name)],
                [.. TierExactKeys(name).Distinct(StringComparer.Ordinal)]);
    }

    // None for a masked name, which the name comparison never reads.
    private static HashSet<string> TierReadingKeys(string name) => NameComparison.HasMask(ZeroAsPunctuation(name)) ? [] : NameTerms.ReadingKeys(name);

    private static IEnumerable<string> TierExactKeys(string name) => NameComparison.ExactKeys(ZeroAsPunctuation(name));

    // 〇 masks a name character but is also the numeral zero (臺北一〇一): the tiers read it as a character the key drops,
    // so no candidate is lost by it.
    private static string ZeroAsPunctuation(string name) => name.Replace('〇', '-');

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

    private double AverageTokenCount(bool cjk) =>
        _aliases.Where(a => a.Cjk == cjk).Select(a => (double)a.TokenIds.Length).DefaultIfEmpty(1).Average();

    private static FrozenDictionary<string, int[]> ExactKeyPostings(AliasTerms[] terms) =>
        terms.SelectMany((t, at) => t.ExactKeys.Select(key => (Key: key, At: at)))
            .GroupBy(x => x.Key, StringComparer.Ordinal)
            .ToFrozenDictionary(g => g.Key, g => g.Select(x => x.At).ToArray(), StringComparer.Ordinal);

    public IReadOnlyList<RetrievedCandidate> Search(string name, int top = 10)
    {
        ArgumentNullException.ThrowIfNull(name);
        return Search([name], top);
    }

    /// <summary>The fused rest is ranked per name and merged by each Profile's best fused score.</summary>
    public IReadOnlyList<RetrievedCandidate> Search(IReadOnlyCollection<string> names, int top = 10)
    {
        ArgumentNullException.ThrowIfNull(names);
        ArgumentOutOfRangeException.ThrowIfNegative(top);
        var (queries, exact, reading, tiered) = Tiers(names, confirmReadings: false);
        if (queries.Count == 0) return [];

        var take = Math.Max(0, top - exact.Count - reading.Count);
        var fusedProfiles = new HashSet<int>();
        var rest = queries.SelectMany(q => TopFusedProfiles(q, tiered, take, fusedProfiles))
            .GroupBy(f => _aliasProfiles.ProfileOf(f.Alias))
            .Select(g => g.OrderByDescending(f => f.Score).ThenBy(f => _aliases[f.Alias].Name, StringComparer.Ordinal).First())
            .OrderByDescending(f => f.Score).ThenBy(f => _aliases[f.Alias].Name, StringComparer.Ordinal)
            .ThenBy(f => _aliases[f.Alias].ProfileKey)
            .Take(take).Select(Candidate).ToList();
        var truncated = exact.Count + reading.Count + fusedProfiles.Count > top;
        return exact.Concat(reading).Concat(rest)
            .Select(c => truncated ? c with { Truncated = true } : c)
            .ToList();
    }

    // The exact tier is the name comparison's EXACT, the same keys on both sides.
    private (List<string> Queries, List<RetrievedCandidate> Exact, List<RetrievedCandidate> Reading, HashSet<int> Tiered) Tiers(IReadOnlyCollection<string> names, bool confirmReadings)
    {
        var queries = names.OfType<string>().Distinct(StringComparer.Ordinal).Where(n => NameTerms.Key(n).Length > 0 && NameComparison.IsName(n)).ToList();
        var exactAliases = queries.SelectMany(TierExactKeys).Distinct(StringComparer.Ordinal)
            .SelectMany(k => _aliasPositionsByKey.GetValueOrDefault(k) ?? []).Distinct().ToArray();
        var tiered = exactAliases.Select(_aliasProfiles.ProfileOf).ToHashSet();
        var readingAliases = ReadingAliases(queries, tiered, confirmReadings);
        tiered.UnionWith(readingAliases.Select(_aliasProfiles.ProfileOf));
        return (queries, Tier(exactAliases, ExactAlias), Tier(readingAliases, Reading), tiered);
    }

    /// <summary>The fused BM25 and NGRAM results are never a Case's candidates (identity-adjudication.md#retrieval-modes).</summary>
    public IReadOnlyList<RetrievedCandidate> Candidates(IReadOnlyCollection<string> names, IReadOnlyCollection<PartiesAndLists.Document> documents, bool organisations = false)
    {
        ArgumentNullException.ThrowIfNull(names);
        ArgumentNullException.ThrowIfNull(documents);
        var byDocument = documents.SelectMany(ByDocument).DistinctBy(c => c.ProfileKey)
            .OrderBy(c => c.MatchedName, StringComparer.Ordinal).ThenBy(c => c.ProfileKey).ToList();
        var found = byDocument.Select(c => c.ProfileKey).ToHashSet();
        var (_, exact, reading, _) = Tiers(names, confirmReadings: true);
        List<RetrievedCandidate> result = [.. byDocument, .. exact.Concat(reading).Where(c => !found.Contains(c.ProfileKey))];
        if (!organisations) return result;
        found.UnionWith(result.Select(c => c.ProfileKey));
        return [.. result, .. ByOrganisationStem(names, found)];
    }

    /// <summary>The rest are listed as not evaluated. ponytail: a judgement call pending real list volumes.</summary>
    public const int MaxCandidates = 100;

    // A short stem is no key (identity-adjudication.md#organisation-name-comparison).
    private List<RetrievedCandidate> ByOrganisationStem(IReadOnlyCollection<string> names, HashSet<ProfileKey> excluded)
    {
        var all = names.Select(OrganisationNames.Stem).OfType<string>().Distinct(StringComparer.Ordinal)
            .SelectMany(stem => _organisationsByStem.GetValueOrDefault(stem) ?? [])
            .Where(h => !excluded.Contains(h.ProfileKey))
            .GroupBy(h => h.ProfileKey)
            .Select(g => g.MinBy(h => h.Name, StringComparer.Ordinal))
            .OrderBy(h => h.Name, StringComparer.Ordinal).ThenBy(h => h.ProfileKey)
            .ToList();
        return [.. all.Take(MaxCandidates).Select(h => new RetrievedCandidate(h.ProfileKey.Id, h.ProfileKey, h.Name, OrganisationStem, 1, RetrievalMode.IndexSearch, all.Count > MaxCandidates))];
    }

    /// <summary>Same type, issuing country and number, as the direct document match compares them.</summary>
    public IReadOnlyList<RetrievedCandidate> ByDocument(PartiesAndLists.Document document)
    {
        ArgumentNullException.ThrowIfNull(document);
        return document.DocumentKey() is { } key && _profilesByDocumentKey.TryGetValue(key, out var holders)
            ? [.. holders.Select(h => new RetrievedCandidate(h.ProfileKey.Id, h.ProfileKey, h.Name, Document, 1, RetrievalMode.IndexSearch))]
            : [];
    }

    // With confirm, a Latin pair the name comparison rejects is dropped; a Han pair is kept for recall (a homophone written
    // for the right character).
    private int[] ReadingAliases(IEnumerable<string> names, HashSet<int> excluded, bool confirm)
    {
        var found = new HashSet<int>();
        var hits = names.SelectMany(name => _readings.AliasesWithAny(TierReadingKeys(name)), (name, at) => (Name: name, At: at));
        foreach (var hit in hits.Where(h => !found.Contains(h.At) && Admits(h.Name, h.At, excluded, confirm))) found.Add(hit.At);
        return [.. found];
    }

    private bool Admits(string name, int at, HashSet<int> excluded, bool confirm) =>
        !excluded.Contains(_aliasProfiles.ProfileOf(at)) && (!confirm || Confirms(name, _aliases[at]));

    private static bool Confirms(string name, Alias alias) =>
        (alias.Cjk && NameTerms.IsCjk(NameTerms.Key(name))) || ComparisonAccepts(name, alias.Name);

    private static bool ComparisonAccepts(string name, string alias) => NameComparison.CompareNames([name], [alias]) switch
    {
        (ComparisonStatus.Exact, _) => true,
        (ComparisonStatus.Partial, NameComparison.NotComparableCrossScript or Findings.RomanizationVariant) => true,
        _ => false,
    };

    private List<RetrievedCandidate> Tier(int[] positions, string route) =>
        positions.Select(at => _aliases[at])
            .GroupBy(a => a.ProfileKey)
            .Select(g => g.MinBy(a => a.Name, StringComparer.Ordinal)!)
            .OrderBy(a => a.Name, StringComparer.Ordinal).ThenBy(a => a.ProfileKey)
            .Select(a => new RetrievedCandidate(a.ProfileKey.Id, a.ProfileKey, a.Name, route, 1, RetrievalMode.IndexSearch))
            .ToList();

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

        public Query(ProfileIndex index, string name)
        {
            var key = NameTerms.Key(name);
            var tokens = NameTerms.Tokens(name).Distinct().ToArray();
            var grams = NameTerms.Grams(key);
            Bm25 = index._bm25.For(tokens);
            GramIds = index._grams.KnownIds(grams);
            GramCount = grams.Count;
            GramSignature = TermOverlap.Signature(GramIds);
            IsGram = Flags(index._grams.TermCount, GramIds);
            NGramFloor = NameTerms.IsCjk(key) ? NGramFloorCjk : NGramFloorLatin;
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

    /// <summary>Each alias once, in the order first posted, none of a Profile a tier already holds.</summary>
    private ref struct ReachedAliases
    {
        private readonly Span<bool> _seen;
        private readonly Span<int> _reached;
        private readonly HashSet<int> _tiered;
        private readonly AliasProfiles _profiles;

        public ReachedAliases(Span<bool> seen, Span<int> reached, HashSet<int> tiered, AliasProfiles profiles)
        {
            _seen = seen;
            _reached = reached;
            _tiered = tiered;
            _profiles = profiles;
        }

        public int Count { get; private set; }

        public void Add(TermPostings postings, IReadOnlyList<int> ids)
        {
            foreach (var id in ids) AddPosting(postings.AliasesWith(id));
        }

        private void AddPosting(ReadOnlySpan<int> aliases)
        {
            foreach (var at in aliases) Add(at);
        }

        private void Add(int at)
        {
            if (_seen[at] || _tiered.Contains(_profiles.ProfileOf(at))) return;
            _seen[at] = true;
            _reached[Count++] = at;
        }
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

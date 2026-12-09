using System.Collections.Frozen;
using Aml.Core.Normalization;
using Aml.Core.Shared;
using Aml.Core.Subjects;

namespace Aml.Core.Retrieval;

/// <summary>How a candidate reached the Case (identity-adjudication.md#retrieval-modes).</summary>
public enum RetrievalMode { DirectReference, ControlledSet, IndexSearch, SourcePage, SourceSearch }

/// <summary>
/// One retrieved Profile. The score only ranks candidates for inspection: it is never an identity probability and never
/// becomes evidence (docs/decisions.md#identity-and-identification). <paramref name="Truncated"/> marks a result list that holds fewer Profiles than matched,
/// or more than asked for because exact alias and reading matches are never cut.
/// </summary>
public sealed record RetrievedCandidate(string ProfileId, string ProfileKey, string MatchedName, string Route, double Score, RetrievalMode Mode, bool Truncated = false);

/// <summary>
/// Search index over Profile names and aliases, and over Profiles' comparable document keys. Exact alias matches (after
/// normalization and controlled variants) form the first tier; aliases sharing a whole-name Pinyin reading key with the
/// query form the second (the whole name reads the same: Chinese characters and their romanizations, one romanization
/// system and another; a retrieval tier only, never an exact match). Neither tier is cut. Word BM25 and character n-gram
/// Dice each rank the remaining Profiles and are fused by reciprocal rank. Results are counted by Profile, never by alias row.
/// </summary>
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

    private sealed record AliasTerms(string ProfileKey, string Name, string Key, bool Cjk, string[] Tokens, string[] Grams, string[] ReadingKeys, string[] ExactKeys);

    // An alias's terms as numbers from the route's postings: tokens in name order with repeats (term frequency), grams
    // distinct (a set). Reading keys are only posted: the reading tier needs no score.
    private sealed record Alias(string ProfileKey, string Name, string Key, bool Cjk, int[] TokenIds, int[] GramIds)
    {
        public ulong GramSignature { get; } = TermOverlap.Signature(GramIds);
    }

    // Built once and never changed: concurrent searches share it without locks. Aliases are addressed by position.
    private readonly Alias[] _aliases;
    private readonly AliasProfiles _aliasProfiles;
    private readonly Bm25Scorer _bm25;
    private readonly FrozenDictionary<string, int[]> _aliasPositionsByKey;
    // Every route scores 0 on an alias that shares no term with the query, so scoring only the posted aliases loses nothing.
    // ponytail: a very common term (a frequent surname, the "^ch" gram) still reaches a large share of the list; add top-k
    // pruning (WAND / MaxScore) or a stop-term cut-off when list-scale latency demands it.
    private readonly TermPostings _tokens;
    private readonly TermPostings _grams;
    private readonly TermPostings _readings;
    // Profiles (key and first name) by comparable document key, ordered by Profile key.
    private readonly FrozenDictionary<string, (string ProfileKey, string Name)[]> _profilesByDocumentKey;
    // Organisation records (key and the name with that stem) by organisation name stem (OrganisationNames.Stem), ordered by
    // name then Profile key, a stem of ShortStemBelow characters or more only; Person and other records are never posted here.
    private readonly FrozenDictionary<string, (string ProfileKey, string Name)[]> _organisationsByStem;

    /// <param name="profiles">A ProfileKey given twice keeps its last Profile only, aliases and term counts included.</param>
    public ProfileIndex(IEnumerable<SourceProfile> profiles)
    {
        var unique = profiles.GroupBy(p => p.ProfileKey, StringComparer.Ordinal).Select(g => g.Last()).ToList();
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
        _aliasPositionsByKey = Postings(_aliases, at => terms[at].ExactKeys);
        _bm25 = new Bm25Scorer(_tokens, _aliases.Length, AverageTokenCount(cjk: false), AverageTokenCount(cjk: true));
        _profilesByDocumentKey = unique
            .SelectMany(p => (p.Documents ?? []).Select(d => (Key: DocumentKeys.ComparableDocumentKey(d, person: false), p.ProfileKey, Name: p.Names.Count > 0 ? p.Names[0] : "")))
            .Where(x => x.Key is not null).Distinct()
            .GroupBy(x => x.Key!, StringComparer.Ordinal)
            .ToFrozenDictionary(g => g.Key, g => g.Select(x => (x.ProfileKey, x.Name)).OrderBy(x => x.ProfileKey, StringComparer.Ordinal).ToArray(), StringComparer.Ordinal);
        _organisationsByStem = unique.Where(p => p.IsOrganisationRecord)
            .SelectMany(p => p.Names.Distinct().Select(name => (Stem: OrganisationNames.Stem(name), p.ProfileKey, Name: name)))
            .Where(x => x.Stem is { Length: >= OrganisationNameWords.ShortStemBelow })
            .GroupBy(x => x.Stem!, StringComparer.Ordinal)
            .ToFrozenDictionary(g => g.Key, g => g.Select(x => (x.ProfileKey, x.Name)).OrderBy(x => x.Name, StringComparer.Ordinal).ThenBy(x => x.ProfileKey, StringComparer.Ordinal).ToArray(),
                StringComparer.Ordinal);
    }

    private static AliasTerms? TermsOf(string profileKey, string name)
    {
        var key = NameTerms.Key(name);
        var punctuationOnly = key.Length == 0 || !NameComparison.IsName(name);
        return punctuationOnly ? null
            : new AliasTerms(profileKey, name, key, NameTerms.IsCjk(key), NameTerms.Tokens(name), [.. NameTerms.Grams(key)], [.. TierReadingKeys(name)],
                [.. TierExactKeys(name).Distinct(StringComparer.Ordinal)]);
    }

    /// <summary>A name's whole-name reading keys for the reading tier; none for a masked name, which the name comparison never reads.</summary>
    private static HashSet<string> TierReadingKeys(string name) => NameComparison.HasMask(ZeroAsPunctuation(name)) ? [] : NameTerms.ReadingKeys(name);

    /// <summary>The name comparison's exact keys (<see cref="NameComparison.ExactKeys"/>), with 〇 read as punctuation.</summary>
    private static IEnumerable<string> TierExactKeys(string name) => NameComparison.ExactKeys(ZeroAsPunctuation(name));

    // 〇 masks a name character for the identity comparison, but is also the numeral zero (臺北一〇一): the tiers keep reading it
    // as a character the key drops, as before it was a mask, so no candidate is lost by it. '-' is read exactly so (no letter,
    // no ideograph, no separator).
    private static string ZeroAsPunctuation(string name) => name.Replace('〇', '-');

    private static (int[] ProfileOf, int Count) ProfileNumbers(Alias[] aliases)
    {
        var numbers = new Dictionary<string, int>(StringComparer.Ordinal);
        var profileOf = aliases.Select(a => numbers.TryGetValue(a.ProfileKey, out var n) ? n : numbers[a.ProfileKey] = numbers.Count).ToArray();
        return (profileOf, numbers.Count);
    }

    private static int[] NameOrder(Alias[] aliases)
    {
        var byName = Enumerable.Range(0, aliases.Length)
            .OrderBy(i => aliases[i].Name, StringComparer.Ordinal).ThenBy(i => aliases[i].ProfileKey, StringComparer.Ordinal).ToArray();
        var order = new int[aliases.Length];
        for (var rank = 0; rank < byName.Length; rank++) order[byName[rank]] = rank;
        return order;
    }

    private double AverageTokenCount(bool cjk) =>
        _aliases.Where(a => a.Cjk == cjk).Select(a => (double)a.TokenIds.Length).DefaultIfEmpty(1).Average();

    private static FrozenDictionary<string, int[]> Postings(Alias[] aliases, Func<int, IEnumerable<string>> terms)
    {
        var postings = new Dictionary<string, List<int>>(StringComparer.Ordinal);
        for (var at = 0; at < aliases.Length; at++)
            foreach (var t in terms(at))
            {
                if (!postings.TryGetValue(t, out var list)) postings[t] = list = [];
                list.Add(at);
            }
        return postings.ToFrozenDictionary(t => t.Key, t => t.Value.ToArray(), StringComparer.Ordinal);
    }

    /// <summary>
    /// Every exact alias match first, then every reading match (neither tier cut, each ordered by alias text), then the
    /// remaining Profiles by reciprocal rank fusion of BM25 and NGRAM, up to <paramref name="top"/> in total. An empty
    /// normalized query returns nothing.
    /// </summary>
    public IReadOnlyList<RetrievedCandidate> Search(string name, int top = 10)
    {
        ArgumentNullException.ThrowIfNull(name);
        return Search([name], top);
    }

    /// <summary>
    /// <see cref="Search(string, int)"/> over several forms of one name: the exact and reading tiers are the union over the
    /// names (a Profile once, exact before reading); the fused rest is ranked per name and merged by each Profile's best fused
    /// score. Names with an empty normalized key are ignored; none left returns nothing.
    /// </summary>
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
            .ThenBy(f => _aliases[f.Alias].ProfileKey, StringComparer.Ordinal)
            .Take(take).Select(Candidate).ToList();
        var truncated = exact.Count + reading.Count + fusedProfiles.Count > top;
        return exact.Concat(reading).Concat(rest)
            .Select(c => truncated ? c with { Truncated = true } : c)
            .ToList();
    }

    /// <summary>
    /// The names with a non-empty key, the exact and reading tiers over all of them, and the Profile numbers of both tiers.
    /// The exact tier is the name comparison's EXACT (<see cref="NameComparison.ExactKeys"/>, the same keys on both sides, 〇
    /// read as punctuation: <see cref="ZeroAsPunctuation"/>); a masked name enters neither tier.
    /// </summary>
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

    /// <summary>
    /// The Profiles a Case is screened against when it asks for the list search (identity-adjudication.md#retrieval-modes):
    /// those holding one of the documents' comparable keys (DOCUMENT), then the exact alias tier, then the reading tier over
    /// all the names; one row a Profile, the first route winning, each route ordered by matched name then Profile key. The
    /// fused BM25 and NGRAM results are never candidates. No Top N, but for the organisation stem route.
    /// </summary>
    /// <param name="organisations">The subject is not a natural person: the ORG_STEM route follows the other routes
    /// (<see cref="ByOrganisationStem"/>). A Case's list search decides it (<c>Cases.ListSearch.Candidates</c>).</param>
    public IReadOnlyList<RetrievedCandidate> Candidates(IReadOnlyCollection<string> names, IReadOnlyCollection<Subjects.Document> documents, bool organisations = false)
    {
        ArgumentNullException.ThrowIfNull(names);
        ArgumentNullException.ThrowIfNull(documents);
        var byDocument = documents.SelectMany(ByDocument).DistinctBy(c => c.ProfileKey, StringComparer.Ordinal)
            .OrderBy(c => c.MatchedName, StringComparer.Ordinal).ThenBy(c => c.ProfileKey, StringComparer.Ordinal).ToList();
        var found = byDocument.Select(c => c.ProfileKey).ToHashSet(StringComparer.Ordinal);
        var (_, exact, reading, _) = Tiers(names, confirmReadings: true);
        List<RetrievedCandidate> result = [.. byDocument, .. exact.Concat(reading).Where(c => !found.Contains(c.ProfileKey))];
        if (!organisations) return result;
        found.UnionWith(result.Select(c => c.ProfileKey));
        return [.. result, .. ByOrganisationStem(names, found)];
    }

    /// <summary>The most candidates a Case's list search evaluates (the rest are listed as not evaluated), and the most the
    /// ORG_STEM route returns. ponytail: a judgement call pending real list volumes.</summary>
    public const int MaxCandidates = 100;

    /// <summary>
    /// The organisation records one of whose names has the same organisation name stem as one of <paramref name="names"/>
    /// (<see cref="OrganisationNames.Stem"/>, at least <see cref="OrganisationNameWords.ShortStemBelow"/> characters: a short
    /// stem is no key; identity-adjudication.md#organisation-name-comparison), outside <paramref name="excluded"/>, one row a
    /// Profile (its name of the smallest text), ordered by that name then Profile key, at most <see cref="MaxCandidates"/>:
    /// past it the rest are left out and every row returned is marked <see cref="RetrievedCandidate.Truncated"/>, which the
    /// Case's list-search record keeps. A masked or blank name has no stem.
    /// </summary>
    private List<RetrievedCandidate> ByOrganisationStem(IReadOnlyCollection<string> names, HashSet<string> excluded)
    {
        var all = names.Select(OrganisationNames.Stem).OfType<string>().Distinct(StringComparer.Ordinal)
            .SelectMany(stem => _organisationsByStem.GetValueOrDefault(stem) ?? [])
            .Where(h => !excluded.Contains(h.ProfileKey))
            .GroupBy(h => h.ProfileKey, StringComparer.Ordinal)
            .Select(g => g.MinBy(h => h.Name, StringComparer.Ordinal))
            .OrderBy(h => h.Name, StringComparer.Ordinal).ThenBy(h => h.ProfileKey, StringComparer.Ordinal)
            .ToList();
        return [.. all.Take(MaxCandidates).Select(h => new RetrievedCandidate(ProfileKeys.IdOf(h.ProfileKey), h.ProfileKey, h.Name, OrganisationStem, 1, RetrievalMode.IndexSearch, all.Count > MaxCandidates))];
    }

    /// <summary>
    /// The Profiles holding <paramref name="document"/>'s comparable key (same type, issuing country and number, as the
    /// direct document match compares them), ordered by Profile key. A document that gives no key returns nothing.
    /// </summary>
    public IReadOnlyList<RetrievedCandidate> ByDocument(Subjects.Document document)
    {
        ArgumentNullException.ThrowIfNull(document);
        return DocumentKeys.ComparableDocumentKey(document, person: false) is { } key && _profilesByDocumentKey.TryGetValue(key, out var holders)
            ? [.. holders.Select(h => new RetrievedCandidate(ProfileKeys.IdOf(h.ProfileKey), h.ProfileKey, h.Name, Document, 1, RetrievalMode.IndexSearch))]
            : [];
    }

    /// <summary>
    /// Aliases sharing a whole-name reading key with any of the names, of Profiles outside <paramref name="excluded"/>. With
    /// <paramref name="confirm"/> (a Case's candidates), a pair is kept when the name comparison finds it EXACT or
    /// ROMANIZATION_VARIANT, when it is across scripts (which the comparison does not compare), or when both names are Han
    /// characters (a homophone written for the right character, kept for recall); a Latin pair the comparison rejects is not.
    /// </summary>
    private int[] ReadingAliases(IEnumerable<string> names, HashSet<int> excluded, bool confirm)
    {
        var found = new HashSet<int>();
        foreach (var name in names)
            foreach (var id in _readings.KnownIds(TierReadingKeys(name)))
                foreach (var at in _readings.AliasesWith(id))
                    if (!excluded.Contains(_aliasProfiles.ProfileOf(at)) && !found.Contains(at) && (!confirm || (_aliases[at].Cjk && NameTerms.IsCjk(NameTerms.Key(name))) || ComparisonAccepts(name, _aliases[at].Name)))
                        found.Add(at);
        return [.. found];
    }

    private static bool ComparisonAccepts(string name, string alias) => NameComparison.CompareNames([name], [alias]) switch
    {
        (ComparisonStatus.Exact, _) => true,
        (ComparisonStatus.Partial, NameComparison.NotComparableCrossScript or Findings.RomanizationVariant) => true,
        _ => false,
    };

    /// <summary>One row per Profile (its alias with the smallest text), ordered by alias text then Profile key.</summary>
    private List<RetrievedCandidate> Tier(int[] positions, string route) =>
        positions.Select(at => _aliases[at])
            .GroupBy(a => a.ProfileKey)
            .Select(g => g.MinBy(a => a.Name, StringComparer.Ordinal)!)
            .OrderBy(a => a.Name, StringComparer.Ordinal).ThenBy(a => a.ProfileKey, StringComparer.Ordinal)
            .Select(a => new RetrievedCandidate(ProfileKeys.IdOf(a.ProfileKey), a.ProfileKey, a.Name, route, 1, RetrievalMode.IndexSearch))
            .ToList();

    /// <summary>
    /// The <paramref name="take"/> best Profiles outside <paramref name="tiered"/> by reciprocal rank fusion of the routes;
    /// every Profile any route ranked is added to <paramref name="fusedProfiles"/>.
    /// </summary>
    private List<FusedProfile> TopFusedProfiles(string name, HashSet<int> tiered, int take, HashSet<int> fusedProfiles)
    {
        using var query = new Query(this, name);
        using var reached = new PooledArray<int>(_aliases.Length);
        var reachedCount = CollectReached(query, tiered, reached);
        var parallel = reachedCount >= MinAliasesForParallelScoring;

        using var bm25 = new PooledArray<double>(reachedCount);
        using var nGram = new PooledArray<double>(reachedCount);
        // Every score is a pure function of the query and one immutable alias, so aliases score in parallel into their own slots.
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

    /// <summary>
    /// The NGRAM route's Dice score, or 0 when even the most the two gram sets could share stays below the route's floor: the
    /// ranking drops a score below the floor either way, so the bound only skips counting, never changes a result.
    /// </summary>
    private static double NGramDice(Query query, Alias a)
    {
        var mostShared = TermOverlap.MaxSharedCount(query.GramCount, query.GramSignature, a.GramIds.Length, a.GramSignature);
        if (TermOverlap.Dice(query.GramCount, a.GramIds.Length, mostShared) < query.NGramFloor) return 0;
        return TermOverlap.Dice(query.GramCount, a.GramIds.Length, TermOverlap.SharedCount(query.IsGram.Span, a.GramIds));
    }

    /// <summary>
    /// A query's terms per route as the index's term numbers, worked out once per search, with a pooled flag per term number
    /// for the overlap routes. Terms no alias holds are left out of the numbers (they match nothing), but still count in
    /// <see cref="GramCount"/>, the query's side of the Dice ratio.
    /// </summary>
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
        return new RetrievedCandidate(ProfileKeys.IdOf(a.ProfileKey), a.ProfileKey, a.Name, RouteNames[fused.Route], fused.Score, RetrievalMode.IndexSearch);
    }

    /// <summary>Distinct aliases posted under any query word or gram, outside the tiers, written to the front of <paramref name="reached"/>.</summary>
    private int CollectReached(Query query, HashSet<int> tiered, PooledArray<int> reached)
    {
        using var seen = new PooledArray<bool>(_aliases.Length, clear: true);
        var count = 0;
        Collect(_tokens, query.TokenIds, seen.Span, reached.Span, ref count);
        Collect(_grams, query.GramIds, seen.Span, reached.Span, ref count);
        return count;

        void Collect(TermPostings postings, IReadOnlyList<int> ids, Span<bool> seenAt, Span<int> reachedAt, ref int count)
        {
            foreach (var id in ids)
                foreach (var at in postings.AliasesWith(id))
                    if (!seenAt[at] && !tiered.Contains(_aliasProfiles.ProfileOf(at)))
                    {
                        seenAt[at] = true;
                        reachedAt[count++] = at;
                    }
        }
    }

    private static void ForEachIndex(int count, bool parallel, Action<int> body)
    {
        if (parallel) Parallel.For(0, count, body);
        else for (var i = 0; i < count; i++) body(i);
    }
}

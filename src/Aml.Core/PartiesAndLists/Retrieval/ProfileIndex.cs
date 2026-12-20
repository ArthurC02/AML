using Aml.Core.PartiesAndLists.Profiles;
using Aml.Core.PartiesAndLists.Retrieval.Aliases;
using Aml.Core.PartiesAndLists.Retrieval.Terms;
using Aml.Core.SharedKernel.Normalization.NameForms;

namespace Aml.Core.PartiesAndLists.Retrieval;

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

    /// <summary>The rest are listed as not evaluated. ponytail: a judgement call pending real list volumes.</summary>
    public const int MaxCandidates = 100;

    // Built once and never changed: concurrent searches share it without locks.
    private readonly Alias[] _aliases;
    private readonly AliasProfiles _aliasProfiles;
    private readonly ExactAliasTier _exact;
    private readonly ReadingTier _reading;
    private readonly FusedRoutes _fused;
    private readonly DocumentRoute _documents;
    private readonly OrganisationStemRoute _organisations;

    /// <param name="profiles">A ProfileKey given twice keeps its last Profile only.</param>
    public ProfileIndex(IEnumerable<SourceProfile> profiles)
    {
        var unique = profiles.GroupBy(p => p.ProfileKey).Select(g => g.Last()).ToList();
        var terms = AliasTerms.Of(unique);
        var tokens = new TermPostings([.. terms.Select(t => t.Tokens)], out var tokenIds);
        var grams = new TermPostings([.. terms.Select(t => t.Grams)], out var gramIds);
        var readings = new TermPostings([.. terms.Select(t => t.ReadingKeys)], out _);
        _aliases = [.. terms.Select((t, i) => new Alias(t.ProfileKey, t.Name, t.Key, t.Cjk, tokenIds[i], gramIds[i]))];
        _aliasProfiles = AliasProfiles.Of(_aliases);
        _exact = new ExactAliasTier(terms);
        _reading = new ReadingTier(readings, _aliases, _aliasProfiles);
        _fused = new FusedRoutes(tokens, grams, _aliases, _aliasProfiles);
        _documents = new DocumentRoute(unique);
        _organisations = new OrganisationStemRoute(unique);
    }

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
        var rest = _fused.Best(queries, tiered, take, fusedProfiles);
        var truncated = exact.Count + reading.Count + fusedProfiles.Count > top;
        return exact.Concat(reading).Concat(rest)
            .Select(c => truncated ? c with { Truncated = true } : c)
            .ToList();
    }

    // The exact tier is the name comparison's EXACT, the same keys on both sides.
    private (List<string> Queries, List<RetrievedCandidate> Exact, List<RetrievedCandidate> Reading, HashSet<int> Tiered) Tiers(IReadOnlyCollection<string> names, bool confirmReadings)
    {
        var queries = names.OfType<string>().Distinct(StringComparer.Ordinal).Where(n => NameTerms.Key(n).Length > 0 && NameComparison.IsName(n)).ToList();
        var exactAliases = _exact.Aliases(queries);
        var tiered = exactAliases.Select(_aliasProfiles.ProfileOf).ToHashSet();
        var readingAliases = _reading.Aliases(queries, tiered, confirmReadings);
        tiered.UnionWith(readingAliases.Select(_aliasProfiles.ProfileOf));
        return (queries, Tier(exactAliases, ExactAlias), Tier(readingAliases, Reading), tiered);
    }

    private List<RetrievedCandidate> Tier(int[] positions, string route) =>
        positions.Select(at => _aliases[at])
            .GroupBy(a => a.ProfileKey)
            .Select(g => g.MinBy(a => a.Name, StringComparer.Ordinal)!)
            .OrderBy(a => a.Name, StringComparer.Ordinal).ThenBy(a => a.ProfileKey)
            .Select(a => new RetrievedCandidate(a.ProfileKey.Id, a.ProfileKey, a.Name, route, 1, RetrievalMode.IndexSearch))
            .ToList();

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
        return [.. result, .. _organisations.Candidates(names, found)];
    }

    /// <summary>Same type, issuing country and number, as the direct document match compares them.</summary>
    public IReadOnlyList<RetrievedCandidate> ByDocument(PartiesAndLists.Document document)
    {
        ArgumentNullException.ThrowIfNull(document);
        return _documents.Holders(document);
    }
}

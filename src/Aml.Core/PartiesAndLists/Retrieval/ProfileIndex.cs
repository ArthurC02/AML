using Aml.Core.PartiesAndLists.Profiles;
using Aml.Core.PartiesAndLists.Retrieval.Aliases;
using Aml.Core.PartiesAndLists.Retrieval.Terms;
using Aml.Core.SharedKernel.Normalization.NameForms;

namespace Aml.Core.PartiesAndLists.Retrieval;

public sealed class ProfileIndex
{
    public const string ExactAlias = "EXACT_ALIAS";
    public const string Bm25 = "BM25";
    public const string NGram = "NGRAM";
    public const string Reading = "READING";
    public const string Document = "DOCUMENT";
    public const string OrganisationStem = "ORG_STEM";

    public const double NGramFloorCjk = 0.3;
    private const double LatinJaccardFloor = 0.3;
    public const double NGramFloorLatin = 2 * LatinJaccardFloor / (1 + LatinJaccardFloor);

    public const int MaxCandidates = 100;

    private readonly Alias[] _aliases;
    private readonly AliasProfiles _aliasProfiles;
    private readonly ExactAliasTier _exact;
    private readonly ReadingTier _reading;
    private readonly FusedRoutes _fused;
    private readonly IdentificationRoute _identifications;
    private readonly OrganisationStemRoute _organisations;

    public ProfileIndex(IEnumerable<SourceProfile> profiles)
    {
        var unique = profiles.GroupBy(p => p.ProfileKey).Select(g => g.Last()).ToList();
        var terms = AliasTerms.Of(unique);
        var tokens = new TermPostings([.. terms.Select(t => t.Tokens)], out var tokenIds);
        var grams = new TermPostings([.. terms.Select(t => t.Grams)], out var gramIds);
        var readings = new TermPostings([.. terms.Select(t => t.ReadingKeys)], out _);
        _aliases = [.. terms.Select((t, i) => new Alias(t.ProfileKey, t.Name, t.Cjk, tokenIds[i], gramIds[i]))];
        _aliasProfiles = new AliasProfiles(_aliases);
        _exact = new ExactAliasTier(terms);
        _reading = new ReadingTier(readings, _aliasProfiles);
        _fused = new FusedRoutes(tokens, grams, _aliasProfiles);
        _identifications = new IdentificationRoute(unique);
        _organisations = new OrganisationStemRoute(unique);
    }

    public IReadOnlyList<RetrievedCandidate> Search(string name, int top = 10)
    {
        ArgumentNullException.ThrowIfNull(name);
        return Search([name], top);
    }

    public IReadOnlyList<RetrievedCandidate> Search(IReadOnlyCollection<string> names, int top = 10)
    {
        ArgumentNullException.ThrowIfNull(names);
        ArgumentOutOfRangeException.ThrowIfNegative(top);
        var (queries, exact, reading, tiered) = Tiers(names, confirmReadings: false);
        if (queries.Count == 0) return [];

        var take = Math.Max(0, top - exact.Count - reading.Count);
        var (rest, fusedProfiles) = _fused.Best(queries, tiered, take);
        var truncated = exact.Count + reading.Count + fusedProfiles > top;
        return exact.Concat(reading).Concat(rest)
            .Select(c => truncated ? c with { Truncated = true } : c)
            .ToList();
    }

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

    public IReadOnlyList<RetrievedCandidate> Candidates(IReadOnlyCollection<string> names, IReadOnlyCollection<PartyIdentification> identifications, bool organisations = false)
    {
        ArgumentNullException.ThrowIfNull(names);
        ArgumentNullException.ThrowIfNull(identifications);
        var byIdentification = identifications.SelectMany(ByIdentification).DistinctBy(c => c.ProfileKey)
            .OrderBy(c => c.MatchedName, StringComparer.Ordinal).ThenBy(c => c.ProfileKey).ToList();
        var found = byIdentification.Select(c => c.ProfileKey).ToHashSet();
        var (_, exact, reading, _) = Tiers(names, confirmReadings: true);
        List<RetrievedCandidate> result = [.. byIdentification, .. exact.Concat(reading).Where(c => !found.Contains(c.ProfileKey))];
        if (!organisations) return result;
        found.UnionWith(result.Select(c => c.ProfileKey));
        return [.. result, .. _organisations.Candidates(names, found)];
    }

    public IReadOnlyList<RetrievedCandidate> ByIdentification(PartyIdentification identification)
    {
        ArgumentNullException.ThrowIfNull(identification);
        return _identifications.Holders(identification);
    }
}

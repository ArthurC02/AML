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

    public IReadOnlyList<RetrievedProfile> Search(string name, int top = 10)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(top);
        if (!IsSearched(name)) return [];
        var (exact, reading, tiered) = Tiers([name], confirmReadings: false);
        List<RetrievedProfile> found = [.. exact, .. reading];
        var take = top - found.Count;
        if (take <= 0) return Marked(found, truncated: take < 0);
        var (best, matched) = _fused.Search(name, tiered, take);
        return Marked([.. found, .. best], truncated: matched > take);
    }

    private static List<RetrievedProfile> Marked(List<RetrievedProfile> found, bool truncated) =>
        truncated ? found.ConvertAll(c => c with { Truncated = true }) : found;

    private static bool IsSearched(string name) => NameComparison.NameKey(name, foldVariants: true).Length > 0 && NameComparison.IsName(name);

    private (List<RetrievedProfile> Exact, List<RetrievedProfile> Reading, HashSet<int> Tiered) Tiers(List<string> queries, bool confirmReadings)
    {
        var exactAliases = _exact.Aliases(queries);
        var tiered = exactAliases.Select(_aliasProfiles.ProfileOf).ToHashSet();
        var readingAliases = _reading.Aliases(queries, tiered, confirmReadings);
        tiered.UnionWith(readingAliases.Select(_aliasProfiles.ProfileOf));
        return (Tier(exactAliases, ExactAlias), Tier(readingAliases, Reading), tiered);
    }

    private List<RetrievedProfile> Tier(int[] positions, string route) =>
        positions.Select(at => _aliases[at])
            .GroupBy(a => a.ProfileKey)
            .Select(g => g.MinBy(a => a.Name, StringComparer.Ordinal)!)
            .OrderBy(a => a.Name, StringComparer.Ordinal).ThenBy(a => a.ProfileKey)
            .Select(a => new RetrievedProfile(a.ProfileKey.Id, a.ProfileKey, a.Name, route))
            .ToList();

    public IReadOnlyList<RetrievedProfile> Candidates(IReadOnlyCollection<string> names, IReadOnlyCollection<PartyIdentification> identifications, bool organisations = false)
    {
        var byIdentification = identifications.SelectMany(_identifications.Holders).DistinctBy(c => c.ProfileKey)
            .OrderBy(c => c.MatchedName, StringComparer.Ordinal).ThenBy(c => c.ProfileKey).ToList();
        var found = byIdentification.Select(c => c.ProfileKey).ToHashSet();
        var (exact, reading, _) = Tiers([.. names.Distinct(StringComparer.Ordinal).Where(IsSearched)], confirmReadings: true);
        List<RetrievedProfile> result = [.. byIdentification, .. exact.Concat(reading).Where(c => !found.Contains(c.ProfileKey))];
        if (!organisations) return result;
        found.UnionWith(result.Select(c => c.ProfileKey));
        return [.. result, .. _organisations.Candidates(names, found)];
    }
}

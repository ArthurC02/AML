using System.Collections.Frozen;
using Aml.Core.PartiesAndLists.Profiles;
using Aml.Core.SharedKernel.Ids;
using Aml.Core.SharedKernel.Normalization.NameForms;

namespace Aml.Core.PartiesAndLists.Retrieval;

/// <summary>A legal person's route: organisation records sharing a name stem (identity-adjudication.md#the-list-search-of-a-case).</summary>
internal sealed class OrganisationStemRoute
{
    private readonly FrozenDictionary<string, (ProfileKey ProfileKey, string Name)[]> _organisationsByStem;

    // A short stem is no key (identity-adjudication.md#organisation-name-comparison).
    public OrganisationStemRoute(IEnumerable<SourceProfile> profiles) =>
        _organisationsByStem = profiles.Where(p => p.IsOrganisationRecord)
            .SelectMany(p => p.Names.Distinct().Select(name => (Stem: OrganisationNames.Stem(name), p.ProfileKey, Name: name)))
            .Where(x => x.Stem is { Length: >= OrganisationNameWords.ShortStemBelow })
            .GroupBy(x => x.Stem!, StringComparer.Ordinal)
            .ToFrozenDictionary(g => g.Key, g => g.Select(x => (x.ProfileKey, x.Name)).OrderBy(x => x.Name, StringComparer.Ordinal).ThenBy(x => x.ProfileKey).ToArray(),
                StringComparer.Ordinal);

    public List<RetrievedCandidate> Candidates(IReadOnlyCollection<string> names, HashSet<ProfileKey> excluded)
    {
        var all = names.Select(OrganisationNames.Stem).OfType<string>().Distinct(StringComparer.Ordinal)
            .SelectMany(stem => _organisationsByStem.GetValueOrDefault(stem) ?? [])
            .Where(h => !excluded.Contains(h.ProfileKey))
            .GroupBy(h => h.ProfileKey)
            .Select(g => g.MinBy(h => h.Name, StringComparer.Ordinal))
            .OrderBy(h => h.Name, StringComparer.Ordinal).ThenBy(h => h.ProfileKey)
            .ToList();
        return [.. all.Take(ProfileIndex.MaxCandidates).Select(h => new RetrievedCandidate(h.ProfileKey.Id, h.ProfileKey, h.Name, ProfileIndex.OrganisationStem, 1,
            RetrievalMode.IndexSearch, all.Count > ProfileIndex.MaxCandidates))];
    }
}

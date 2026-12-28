using System.Collections.Frozen;
using Aml.Core.PartiesAndLists.Profiles;
using Aml.Core.SharedKernel.Ids;

namespace Aml.Core.PartiesAndLists.Retrieval;

internal sealed class IdentificationRoute
{
    private readonly FrozenDictionary<string, (ProfileKey ProfileKey, string Name)[]> _profilesByIdentificationKey;

    public IdentificationRoute(IEnumerable<SourceProfile> profiles) =>
        _profilesByIdentificationKey = profiles
            .SelectMany(p => (p.Identifications ?? []).Select(d => (Key: d.IdentificationKey(), p.ProfileKey, Name: p.Names.Count > 0 ? p.Names[0] : "")))
            .Where(x => x.Key is not null).Distinct()
            .GroupBy(x => x.Key!, StringComparer.Ordinal)
            .ToFrozenDictionary(g => g.Key, g => g.Select(x => (x.ProfileKey, x.Name)).OrderBy(x => x.ProfileKey).ToArray(), StringComparer.Ordinal);

    public IReadOnlyList<RetrievedCandidate> Holders(PartyIdentification identification) =>
        identification.IdentificationKey() is { } key && _profilesByIdentificationKey.TryGetValue(key, out var holders)
            ? [.. holders.Select(h => new RetrievedCandidate(h.ProfileKey.Id, h.ProfileKey, h.Name, ProfileIndex.Document, 1, RetrievalMode.IndexSearch))]
            : [];
}

using System.Collections.Frozen;
using Aml.Core.PartiesAndLists.Profiles;
using Aml.Core.SharedKernel.Ids;

namespace Aml.Core.PartiesAndLists.Retrieval;

internal sealed class DocumentRoute
{
    private readonly FrozenDictionary<string, (ProfileKey ProfileKey, string Name)[]> _profilesByDocumentKey;

    public DocumentRoute(IEnumerable<SourceProfile> profiles) =>
        _profilesByDocumentKey = profiles
            .SelectMany(p => (p.Documents ?? []).Select(d => (Key: d.DocumentKey(), p.ProfileKey, Name: p.Names.Count > 0 ? p.Names[0] : "")))
            .Where(x => x.Key is not null).Distinct()
            .GroupBy(x => x.Key!, StringComparer.Ordinal)
            .ToFrozenDictionary(g => g.Key, g => g.Select(x => (x.ProfileKey, x.Name)).OrderBy(x => x.ProfileKey).ToArray(), StringComparer.Ordinal);

    public IReadOnlyList<RetrievedCandidate> Holders(Document document) =>
        document.DocumentKey() is { } key && _profilesByDocumentKey.TryGetValue(key, out var holders)
            ? [.. holders.Select(h => new RetrievedCandidate(h.ProfileKey.Id, h.ProfileKey, h.Name, ProfileIndex.Document, 1, RetrievalMode.IndexSearch))]
            : [];
}

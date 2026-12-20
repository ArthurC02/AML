using Aml.Core.Cases;
using Aml.Services.PartiesAndLists;
using Aml.Services.Ports;

namespace Aml.Services.Cases;

/// <summary>Which list version each Profile file's content came from; without a list store every Profile is from the Case's files.</summary>
public sealed class ProfileLineage(IProfileExports exports, IListStore? lists = null)
{
    public async Task<IReadOnlyList<ProfileUse>> UsesAsync(CaseInput input, IReadOnlyDictionary<string, string>? files, CancellationToken ct)
    {
        var hashes = input.Profiles.Keys.OrderBy(id => id.Value, StringComparer.Ordinal).Select(id =>
        {
            var content = files?.FirstOrDefault(f => ProfileFiles.IdOf(f.Key) == id).Value;
            return (Id: id, Hash: content is null ? null : ProfileFiles.Hash(content, exports));
        }).ToList();
        var withFiles = hashes.Where(h => h.Hash is not null).Select(h => h.Id).ToList();
        // One query for the whole Case: the latest list version holding each content, without the texts.
        var listVersions = lists is null || withFiles.Count == 0 ? []
            : (await lists.ContentVersionsAsync(withFiles, ct).ConfigureAwait(false)).ToDictionary(v => (v.ProfileId, v.ContentHash), v => v.Version);
        return hashes.Select(h => h.Hash is not null && listVersions.TryGetValue((h.Id, h.Hash), out var version)
            ? new ProfileUse(h.Id, AnalysisLineage.ListDatabase, version, h.Hash)
            : new ProfileUse(h.Id, AnalysisLineage.CaseFiles, null, h.Hash)).ToList();
    }
}

using Aml.Core.Cases;
using Aml.Core.IdentityAdjudication.MatchWeights;
using Aml.Services.PartiesAndLists;
using Aml.Services.Ports;

namespace Aml.Services.Cases;

public sealed class ProfileLineage(IProfileExports exports, string appVersion, IListStore? lists = null)
{
    public async Task<AnalysisLineage> OfAsync(GatheredInput gathered, DateOnly asOf, IdentityRules rules, CancellationToken ct) =>
        AnalysisLineage.Of(gathered.Input, await UsesAsync(gathered, ct).ConfigureAwait(false), asOf, appVersion, rules);

    private async Task<IReadOnlyList<ProfileUse>> UsesAsync(GatheredInput gathered, CancellationToken ct)
    {
        var hashes = gathered.Input.Profiles.Keys.OrderBy(id => id.Value, StringComparer.Ordinal).Select(id =>
        {
            var content = gathered.Files.FirstOrDefault(f => ProfileFiles.IdOf(f.Key) == id).Value;
            return (Id: id, Hash: content is null ? null : ProfileFiles.Hash(content, exports));
        }).ToList();
        var withFiles = hashes.Where(h => h.Hash is not null).Select(h => h.Id).ToList();
        var listVersions = lists is null || withFiles.Count == 0 ? []
            : (await lists.ContentVersionsAsync(withFiles, ct).ConfigureAwait(false)).ToDictionary(v => (v.ProfileId, v.ContentHash), v => v.Version);
        return hashes.Select(h => h.Hash is not null && listVersions.TryGetValue((h.Id, h.Hash), out var version)
            ? new ProfileUse(h.Id, AnalysisLineage.ListDatabase, version, h.Hash)
            : new ProfileUse(h.Id, AnalysisLineage.CaseFiles, null, h.Hash)).ToList();
    }
}

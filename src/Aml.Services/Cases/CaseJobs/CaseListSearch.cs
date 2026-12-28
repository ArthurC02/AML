using Aml.Contracts.Cases;
using Aml.Core.PartiesAndLists.Parties;
using Aml.Core.PartiesAndLists.Retrieval;
using Aml.Core.SharedKernel.Ids;
using Aml.Services.PartiesAndLists;

namespace Aml.Services.Cases.CaseJobs;

public static class CaseListSearch
{
    public static async Task<IReadOnlyDictionary<string, string>> FilesAsync(ListService lists, ScreenedSubject subject, IEnumerable<string> sentFileNames,
        CancellationToken ct)
    {
        var (version, profiles, texts) = await lists.CurrentIndexAsync(ct).ConfigureAwait(false);
        var candidates = profiles.Candidates(subject.Names, subject.AllIdentifications(), organisations: subject.IsEntity);
        var sent = sentFileNames.Select(ProfileFiles.IdOf).OfType<ProfileId>().ToHashSet();
        var files = new Dictionary<string, string>(StringComparer.Ordinal) { [CaseFiles.ListSearch.FileName] = CaseFiles.ListSearch.Write(new(version, candidates)) };
        foreach (var id in candidates.Take(ProfileIndex.MaxCandidates).Select(c => c.ProfileId).Where(id => !sent.Contains(id) && texts.ContainsKey(id)))
            files[ProfileFiles.FileName(id)] = texts[id];
        return files;
    }
}

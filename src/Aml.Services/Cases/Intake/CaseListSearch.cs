using Aml.Contracts.PartiesAndLists;
using Aml.Core.Cases;
using Aml.Core.IdentityAdjudication.DecisionOrder;
using Aml.Core.PartiesAndLists.Parties;
using Aml.Core.PartiesAndLists.Retrieval;
using Aml.Core.SharedKernel.Ids;
using Aml.Services.PartiesAndLists;

namespace Aml.Services.Cases.Intake;

public static class CaseListSearch
{
    public static async Task<IReadOnlyDictionary<string, string>> FilesAsync(ListService lists, ScreenedSubject subject, IEnumerable<string> sentFileNames,
        CancellationToken ct)
    {
        var (version, profiles, texts) = await lists.CurrentIndexAsync(ct).ConfigureAwait(false);
        var candidates = profiles.Candidates(subject.Names, IdentityDecisionPolicy.SearchIdentifications(subject), organisations: subject.IsEntity);
        var sent = sentFileNames.Select(ProfileFiles.IdOf).OfType<ProfileId>().ToHashSet();
        var files = new Dictionary<string, string>(StringComparer.Ordinal) { [ListSearchFile.FileName] = ListSearchSnapshot.Write(new(version, candidates)) };
        foreach (var id in candidates.Take(ProfileIndex.MaxCandidates).Select(c => c.ProfileId).Where(id => !sent.Contains(id) && texts.ContainsKey(id)))
            files[ProfileFiles.FileName(id)] = texts[id];
        return files;
    }
}

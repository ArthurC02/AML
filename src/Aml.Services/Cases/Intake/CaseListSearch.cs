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
        var found = await lists.SearchAsync(subject, IdentityDecisionPolicy.SearchIdentifications(subject), ct).ConfigureAwait(false);
        var sent = sentFileNames.Select(ProfileFiles.IdOf).OfType<ProfileId>().ToHashSet();
        var files = new Dictionary<string, string>(StringComparer.Ordinal) { [ListSearchFile.FileName] = ListSearch.Write(found.Snapshot) };
        foreach (var id in found.Snapshot.Candidates.Select(c => c.ProfileId).Where(id => !sent.Contains(id) && found.Texts.ContainsKey(id)))
            files[ProfileFiles.FileName(id)] = found.Texts[id];
        return files;
    }
}

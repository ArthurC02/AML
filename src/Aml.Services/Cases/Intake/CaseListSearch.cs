using Aml.Contracts.PartiesAndLists;
using Aml.Core.Cases;
using Aml.Core.IdentityAdjudication.DecisionOrder;
using Aml.Core.PartiesAndLists.Parties;
using Aml.Core.PartiesAndLists.Retrieval;
using Aml.Core.SharedKernel.Ids;
using Aml.Services.PartiesAndLists;

namespace Aml.Services.Cases.Intake;

/// <summary>A Case's list search, kept as input files (identity-adjudication.md#retrieval-modes): a Profile file the caller
/// sent wins; nothing leaves.</summary>
public static class CaseListSearch
{
    public static async Task<IReadOnlyDictionary<string, string>> FilesAsync(ListService lists, ScreenedSubject subject, IEnumerable<string> sentFileNames,
        CancellationToken ct)
    {
        var found = await lists.SearchAsync(subject, IdentityDecisionPolicy.SearchDocuments(subject), ct).ConfigureAwait(false);
        var sent = sentFileNames.Select(ProfileFiles.IdOf).OfType<ProfileId>().ToHashSet();
        var files = new Dictionary<string, string>(StringComparer.Ordinal) { [ListSearchFile.FileName] = ListSearch.Write(found.Snapshot) };
        foreach (var c in found.Snapshot.Candidates.Where(c => !sent.Contains(c.ProfileId) && found.Texts.ContainsKey(c.ProfileId)))
            files[ProfileFiles.FileName(c.ProfileId)] = found.Texts[c.ProfileId];
        return files;
    }
}

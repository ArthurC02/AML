using Aml.Contracts.PartiesAndLists;
using Aml.Core.Cases;
using Aml.Core.IdentityAdjudication;
using Aml.Core.PartiesAndLists;
using Aml.Core.PartiesAndLists.Retrieval;
using Aml.Services.PartiesAndLists;

namespace Aml.Services.Cases;

/// <summary>A Case's list search, kept as input files (identity-adjudication.md#retrieval-modes): a Profile file the caller
/// sent wins; nothing leaves.</summary>
public static class CaseListSearch
{
    public static async Task<IReadOnlyDictionary<string, string>> FilesAsync(ListService lists, ScreenedSubject subject, IEnumerable<string> sentFileNames,
        CancellationToken ct)
    {
        var found = await lists.SearchAsync(subject, IdentityDecisionPolicy.SearchDocuments(subject), ct).ConfigureAwait(false);
        var sent = sentFileNames.Select(ProfileFiles.IdOf).OfType<string>().ToHashSet(StringComparer.Ordinal);
        var files = new Dictionary<string, string>(StringComparer.Ordinal) { [ListSearchFile.FileName] = ListSearch.Write(found.Snapshot) };
        foreach (var c in found.Snapshot.Candidates.Where(c => !sent.Contains(c.ProfileId)))
            if (found.Texts.TryGetValue(c.ProfileId, out var text))
                files[ProfileFiles.FileName(c.ProfileId)] = text;
        return files;
    }
}

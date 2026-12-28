using Aml.Core.PartiesAndLists.Retrieval;
using Aml.Core.SharedKernel.Ids;
using Aml.Services.Ports;

namespace Aml.Services.Cases;

public enum CandidateSource { CaseTable, ListSearch }

public sealed class CaseCandidates(ICaseStore caseStore, ICaseInputFiles caseFiles)
{
    public async Task<IReadOnlyList<RetrievedProfile>?> GetAsync(CaseId caseId, CandidateSource source, int top, CancellationToken ct)
    {
        var input = await caseStore.LatestInputAsync(caseId, ct).ConfigureAwait(false);
        if (input is null) return null;
        IReadOnlyList<RetrievedProfile> all = source switch
        {
            CandidateSource.ListSearch => caseFiles.Read(input).Retrieved?.Candidates ?? [],
            _ => [.. caseFiles.Read(input).Rows.GroupBy(r => r.ProfileId)
                .Select(g => new RetrievedProfile(g.Key, ProfileKey.Of(g.Key), g.First().MatchedName, "CASE_TABLE", RetrievalMode.ControlledSet))],
        };
        return all.Take(top).Select(c => c with { Truncated = c.Truncated || all.Count > top }).ToList();
    }
}

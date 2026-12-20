using Aml.Core.PartiesAndLists.Retrieval;
using Aml.Core.SharedKernel.Ids;
using Aml.Services.Ports;

namespace Aml.Services.Cases;

public enum CandidateSource { CaseTable, ListSearch }

/// <summary>The candidate Profiles a Case was screened against, read from its latest input.</summary>
public sealed class CaseCandidates(ICaseStore caseStore, ICaseInputFiles caseFiles)
{
    public async Task<IReadOnlyList<RetrievedCandidate>?> GetAsync(CaseId caseId, CandidateSource source, int top, CancellationToken ct)
    {
        var input = await caseStore.LatestInputAsync(caseId, ct).ConfigureAwait(false);
        if (input is null) return null;
        var all = source switch
        {
            CandidateSource.ListSearch => (caseFiles.Read(input).Retrieved?.Candidates ?? [])
                .Select(c => new RetrievedCandidate(c.ProfileId, c.ProfileKey, c.MatchedName, c.Route, 1, c.Mode)).ToList(),
            _ => caseFiles.Read(input).Rows.GroupBy(r => r.ProfileId)
                .Select(g => new RetrievedCandidate(g.Key, ProfileKey.Of(g.Key), g.First().MatchedName, "CASE_TABLE", 1, RetrievalMode.ControlledSet)).ToList(),
        };
        return all.Take(top).Select(c => c with { Truncated = all.Count > top }).ToList();
    }
}

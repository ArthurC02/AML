using Aml.Core.Cases.JudgmentLookups;
using Aml.Core.SharedKernel.Ids;

namespace Aml.Services.Ports;

public interface IJudgmentLookupStore
{
    Task QueueAsync(JudgmentLookupRun run, NewJob job, CancellationToken ct);

    Task<JudgmentLookupRun?> GetAsync(LookupId lookupId, CancellationToken ct);

    Task<JudgmentLookupRun?> LatestAsync(CaseId caseId, CancellationToken ct);

    Task<bool> SaveAsync(JudgmentLookupRun run, string leaseOwner, CancellationToken ct);
}

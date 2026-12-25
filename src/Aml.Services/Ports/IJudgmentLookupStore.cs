using Aml.Core.Cases.JudgmentLookups;
using Aml.Core.SharedKernel.Ids;

namespace Aml.Services.Ports;

public interface IJudgmentLookupStore
{
    /// <summary>One transaction with its LOOK_UP_JUDGMENTS job.</summary>
    Task QueueAsync(JudgmentLookupRun run, NewJob job, CancellationToken ct);

    /// <summary>A run whose job was dead-lettered reads FAILED with the job's error code.</summary>
    Task<JudgmentLookupRun?> GetAsync(LookupId lookupId, CancellationToken ct);

    /// <summary>The run asked for last, whatever became of it; null when the Case has none.</summary>
    Task<JudgmentLookupRun?> LatestAsync(CaseId caseId, CancellationToken ct);

    /// <summary>False, writing nothing, when <paramref name="leaseOwner"/> no longer holds the run's job.</summary>
    Task<bool> SaveAsync(JudgmentLookupRun run, string leaseOwner, CancellationToken ct);
}

using Aml.Core.Search;
using Aml.Core.SharedKernel.Ids;

namespace Aml.Services.Ports;

public sealed record WrittenFile(string Name, string Sha256);

/// <summary>Saved before a run's job writes: the revision it read and the files naming the run, as a lineage holds them.</summary>
public sealed record SearchWriteIntent(int BasisRevision, IReadOnlyList<WrittenFile> Files);

/// <summary>Stored with the Case, inside the bank (external-sources.md#grounding-search-source-3).</summary>
public interface ISearchStore
{
    /// <summary>One transaction with its SEARCH_WEB job.</summary>
    Task QueueAsync(SearchRun run, NewJob job, CancellationToken ct);

    /// <summary>A run whose job was dead-lettered reads FAILED with the job's error code.</summary>
    Task<SearchRun?> GetAsync(SearchId searchId, CancellationToken ct);

    /// <summary>The run asked for last, whatever became of it; null when the Case has none.</summary>
    Task<SearchRun?> LatestAsync(CaseId caseId, CancellationToken ct);

    /// <summary>False, writing nothing, when <paramref name="leaseOwner"/> no longer holds the run's job (below too).</summary>
    Task<bool> SaveAsync(SearchRun run, string leaseOwner, CancellationToken ct);

    Task<bool> SaveIntentAsync(SearchId searchId, SearchWriteIntent intent, string leaseOwner, CancellationToken ct);

    Task<SearchWriteIntent?> GetIntentAsync(SearchId searchId, CancellationToken ct);
}

using Aml.Core.Search;

namespace Aml.Services.Ports;

/// <summary>Stored with the Case, inside the bank (external-sources.md#grounding-search-source-3).</summary>
public interface ISearchStore
{
    /// <summary>One transaction with its SEARCH_WEB job.</summary>
    Task QueueAsync(SearchRun run, NewJob job, CancellationToken ct);

    /// <summary>A run whose job was dead-lettered reads FAILED with the job's error code.</summary>
    Task<SearchRun?> GetAsync(string searchId, CancellationToken ct);

    Task SaveAsync(SearchRun run, CancellationToken ct);
}

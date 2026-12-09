using Aml.Core.Pages;

namespace Aml.Services.Ports;

/// <summary>The grounding search's runs, stored with the Case (Runtime Query half; external-sources.md#grounding-search-source-3).</summary>
public interface ISearchStore
{
    /// <summary>Stores a new run and queues its SEARCH_WEB job in one transaction.</summary>
    Task QueueAsync(SearchRun run, NewJob job, CancellationToken ct);

    /// <summary>The run, or null. A run whose job was dead-lettered reads FAILED with the job's error code.</summary>
    Task<SearchRun?> GetAsync(string searchId, CancellationToken ct);

    /// <summary>Stores the run's new state.</summary>
    Task SaveAsync(SearchRun run, CancellationToken ct);
}

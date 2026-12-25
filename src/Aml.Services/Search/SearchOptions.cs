using Aml.Core.PublicTextReading.Pages;
using Aml.Core.Search;
using Aml.Services.Jobs;
using Aml.Services.PublicTextReading.Pages;

namespace Aml.Services.Search;

/// <summary>A search run's own settings; the provider's and the allowlist are <see cref="GroundingSearch"/>'s.</summary>
public sealed record SearchOptions
{
    public int MaxQueries { get; init; } = 4;

    /// <summary>Search:MaxWaitMinutes; past it the pages still PENDING are PAGE_NOT_SETTLED.</summary>
    public TimeSpan MaxWait { get; init; } = TimeSpan.FromMinutes(60);

    /// <summary>30 s: most fetches end within it, leaving the 2 min attempt time for its queries and re-analysis.</summary>
    public TimeSpan PageWait { get; init; } = TimeSpan.FromSeconds(30);

    /// <summary>The longest a run can need its pages, term by term as platform-contract.md#transient-bound derives it.</summary>
    public TimeSpan LongestRun(BatchOptions batch)
    {
        var uncounted = 2 + batch.MaxReleases;
        var seconds = MaxWait.TotalSeconds + uncounted * batch.Timeout.TotalSeconds + batch.MaxAttempts * batch.Lease.TotalSeconds
            + batch.RetryDelay.TotalSeconds * Math.Pow(2, batch.MaxAttempts - 1) + (uncounted + batch.MaxAttempts) * batch.PollInterval.TotalSeconds;
        return TimeSpan.FromSeconds(Math.Min(seconds, TimeSpan.MaxValue.TotalSeconds / 2));
    }

    /// <param name="searches">Whether this host runs searches at all: only then must a run end within the transient bound.</param>
    public void Validate(BatchOptions batch, bool searches)
    {
        if (MaxQueries < 0) throw new InvalidOperationException("Search:MaxQueries must not be negative.");
        PageReceiving.ValidateWaits(MaxWait, PageWait, batch.Timeout, "Search");
        if (searches && LongestRun(batch) is var longest && longest > PageReceiver.TransientFor)
            throw new InvalidOperationException($"A search run can need its pages for {longest.TotalMinutes:0.#} minutes, and they are held for {PageReceiver.TransientFor.TotalMinutes:0}: lower "
                + "Search:MaxWaitMinutes, Batch:Timeout, Batch:Lease, Batch:MaxAttempts, Batch:MaxReleases, Batch:RetryDelay or Batch:PollInterval.");
        // A run's kept pages are all read in one wait.
        if (PageWait > TimeSpan.Zero && MaxQueries * SearchQueries.ResultsPerQuery > IReceivedPages.MaxWaitedPageIds)
            throw new InvalidOperationException($"Search:MaxQueries may keep more pages than one wait reads ({IReceivedPages.MaxWaitedPageIds}): lower it to "
                + $"{IReceivedPages.MaxWaitedPageIds / SearchQueries.ResultsPerQuery} at most, or set Search:PageWaitSeconds to 0.");
    }
}

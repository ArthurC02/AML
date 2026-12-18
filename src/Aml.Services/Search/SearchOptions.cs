using Aml.Core.PublicTextReading.Pages;
using Aml.Core.Search;
using Aml.Services.PublicTextReading.Pages;

namespace Aml.Services.Search;

public sealed record SearchOptions
{
    public int MaxQueries { get; init; } = 4;

    /// <summary>An exact host, or a leading-dot entry for every host under it; empty keeps nothing.</summary>
    public IReadOnlyList<string> AllowedHosts { get; init; } = [];

    /// <summary>Search:MaxWaitMinutes; past it the pages still PENDING are PAGE_NOT_SETTLED.</summary>
    public TimeSpan MaxWait { get; init; } = TimeSpan.FromMinutes(60);

    /// <summary>30 s: most fetches end within it, leaving the 2 min attempt time for its queries and re-analysis.</summary>
    public TimeSpan PageWait { get; init; } = TimeSpan.FromSeconds(30);

    public IReadOnlyList<string> Entries() =>
        [.. AllowedHosts.Select(h => SearchFilter.Entry(h) ?? throw new InvalidOperationException($"Search:AllowedHosts holds '{h}', which is no host name."))];

    public void Validate(TimeSpan batchTimeout)
    {
        if (MaxQueries < 0) throw new InvalidOperationException("Search:MaxQueries must not be negative.");
        PageReceiving.ValidateWaits(MaxWait, PageWait, batchTimeout, "Search");
        // A run's kept pages are all read in one wait.
        if (PageWait > TimeSpan.Zero && MaxQueries * SearchQueries.ResultsPerQuery > IReceivedPages.MaxWaitedPageIds)
            throw new InvalidOperationException($"Search:MaxQueries may keep more pages than one wait reads ({IReceivedPages.MaxWaitedPageIds}): lower it to "
                + $"{IReceivedPages.MaxWaitedPageIds / SearchQueries.ResultsPerQuery} at most, or set Search:PageWaitSeconds to 0.");
        _ = Entries();
    }
}

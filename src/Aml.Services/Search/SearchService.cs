using System.Text.Json;
using Aml.Contracts.Json;
using Aml.Core.PartiesAndLists;
using Aml.Core.PublicTextReading.Pages;
using Aml.Core.Search;
using Aml.Services.Jobs;
using Aml.Services.Ports;
using Aml.Services.PublicTextReading;

namespace Aml.Services.Search;

/// <summary>The SEARCH_WEB job's payload: never a name or anything else of the customer.</summary>
public sealed record SearchJob(string SearchId);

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

/// <summary>Never a query text or a name.</summary>
public delegate void SearchObserver(string searchId, SearchRunStatus status, int queriesSent, int pagesKept);

/// <summary>Pinned: the kept pages the found-page gate lets into the Case.</summary>
public sealed record SettledSearch(SearchRun Run, IReadOnlyList<SearchResult> Kept, IReadOnlyDictionary<SearchResult, SearchResult> Settled,
    IReadOnlyList<PageRecord> Pinned);

/// <summary>The grounding search, on the bank host in either mode (external-sources.md#grounding-search-source-3).</summary>
public sealed class SearchService(ISearchStore store, IReceivedPages pages, SearchOptions options, TimeProvider clock,
    IWebSearch? search = null, SearchObserver? observe = null, Action<string, string>? releaseFailed = null)
{
    public const string PagesPending = "SEARCH_PAGES_PENDING";

    private readonly IReadOnlyList<string> entries = options.Entries();

    public bool Configured => search is not null;

    public async Task<SearchRun> QueueAsync(string caseId, CancellationToken ct)
    {
        if (!Configured) throw new InvalidOperationException("No web search provider is configured.");
        var searchId = Guid.NewGuid().ToString();
        var job = new NewJob(Guid.CreateVersion7().ToString(), JobTypes.SearchWeb, Guid.CreateVersion7().ToString(), $"{JobTypes.SearchWeb}:{searchId}",
            JsonSerializer.Serialize(new SearchJob(searchId), AmlJson.Options));
        var run = new SearchRun(searchId, caseId, SearchRunStatus.Queued, null, job.JobId, job.BatchId, clock.GetUtcNow());
        await store.QueueAsync(run, job, ct).ConfigureAwait(false);
        observe?.Invoke(searchId, run.Status, 0, 0);
        return run;
    }

    public async Task<SearchRun> GetAsync(string searchId, CancellationToken ct) =>
        await store.GetAsync(searchId, ct).ConfigureAwait(false) ?? throw new InvalidOperationException($"Search {searchId} is not stored");

    /// <summary>A run searched already is returned as it is. Only the queries' text leaves, to the provider.</summary>
    public async Task<SearchRun> SearchOnceAsync(SearchRun run, Func<ScreenedSubject> subject, Func<Task> beforeWrite, CancellationToken ct)
    {
        if (run.SearchedAt is not null) return run;
        var screened = subject();
        var queries = SearchQueries.Build(screened.Names, screened.IsEntity, options.MaxQueries).ToList();
        var found = await SendAsync(queries, ct).ConfigureAwait(false);
        var results = await SubmitKeptAsync(SearchFilter.Filter(found, entries).ToList(), ct).ConfigureAwait(false);
        run = run with
        {
            Status = SearchRunStatus.Waiting,
            Problem = null,
            CompletedAt = null,
            Provider = search!.Provider,
            SearchedAt = clock.GetUtcNow(),
            Queries = queries,
            Results = results,
        };
        await beforeWrite().ConfigureAwait(false);
        await store.SaveAsync(run, ct).ConfigureAwait(false);
        Observe(run);
        return run;
    }

    // Each query sent, in order, numbered from 1 among all the queries built.
    private async Task<List<(int, IReadOnlyList<WebSearchResult>)>> SendAsync(List<SearchQuery> queries, CancellationToken ct)
    {
        var found = new List<(int, IReadOnlyList<WebSearchResult>)>();
        foreach (var i in Enumerable.Range(0, queries.Count).Where(i => queries[i].Outcome == SearchQueryOutcome.Sent))
        {
            var answer = await search!.SearchAsync(queries[i].Text, SearchQueries.ResultsPerQuery, ct).ConfigureAwait(false);
            found.Add((i + 1, answer.Results));
            // Kept with the query for display beside its results, as the provider requires.
            queries[i] = queries[i] with { SearchSuggestions = answer.SearchSuggestions };
        }
        return found;
    }

    private async Task<List<SearchResult>> SubmitKeptAsync(List<SearchResult> filtered, CancellationToken ct)
    {
        var submitted = new Queue<PageReceipt>(await pages.SubmitAsync(
            [.. filtered.Where(r => r.Outcome == SearchResultOutcome.Kept).Select(SearchFilter.Canonical)], transient: true, ct).ConfigureAwait(false));
        return filtered.Select(r => r.Outcome == SearchResultOutcome.Kept ? r with { PageStatus = submitted.Dequeue().Status } : r).ToList();
    }

    /// <summary>Throws <see cref="PagesPendingException"/> while a kept page is still to wait for.</summary>
    public async Task<SettledSearch> SettleAsync(SearchRun run, CancellationToken ct)
    {
        var kept = run.Results!.Where(r => r.Outcome == SearchResultOutcome.Kept).ToList();
        var waitOver = clock.GetUtcNow() >= run.SearchedAt!.Value + options.MaxWait;
        var found = await pages.SettleAsync(kept.Select(r => r.PageId!.Value), waitOver ? TimeSpan.Zero : options.PageWait, ct).ConfigureAwait(false);
        // Past the wait each is read as it stands: whether it was queued again after the search decides whether it is waited for.
        var pending = kept.Select(r => r.PageId!.Value).Where(id => !found.ContainsKey(id)).Distinct().ToList();
        if (waitOver) await ReadAsTheyStandAsync(found, pending, ct).ConfigureAwait(false);
        // A kept page gone since (released by another run, or past the one-day bound) is submitted again and waited for even
        // past MaxWait, as is any page queued again after the search: it had settled before it went. Its own FETCH_PAGE job,
        // which ends within its retries, bounds that wait.
        var gone = kept.Where(r => found.TryGetValue(r.PageId!.Value, out var page) && page is null).ToList();
        if (gone.Count > 0)
        {
            await pages.SubmitAsync([.. gone.Select(SearchFilter.Canonical)], transient: true, ct).ConfigureAwait(false);
            throw new PagesPendingException(PagesPending);
        }
        if (!waitOver && pending.Count > 0) throw new PagesPendingException(PagesPending);
        return Settled(run, kept, [.. kept.Select(r => found[r.PageId!.Value])], waitOver);
    }

    private async Task ReadAsTheyStandAsync(Dictionary<PageId, PageRecord?> found, List<PageId> pending, CancellationToken ct)
    {
        foreach (var id in pending) found[id] = await pages.GetAsync(id, ct).ConfigureAwait(false);
    }

    private SettledSearch Settled(SearchRun run, List<SearchResult> kept, List<PageRecord?> read, bool waitOver)
    {
        var requeued = read.Select(p => p!.RequestedAt > run.SearchedAt!.Value).ToList();
        if (read.Select((p, i) => p is { Status: PageStatus.Pending } && (!waitOver || requeued[i])).Any(wait => wait)) throw new PagesPendingException(PagesPending);
        var settled = kept.Zip(read).ToDictionary(x => x.First, x => FoundPages.Settle(x.First, x.Second!, entries, waitOver));
        var pinned = kept.Zip(read).Where(x => settled[x.First].Use == PageOutcome.Pinned).Select(x => x.Second!).ToList();
        return new SettledSearch(run, kept, settled, pinned);
    }

    public async Task SaveIntentAsync(string searchId, SearchWriteIntent intent, Func<Task> beforeWrite, CancellationToken ct)
    {
        await beforeWrite().ConfigureAwait(false);
        await store.SaveIntentAsync(searchId, intent, ct).ConfigureAwait(false);
    }

    public Task<SearchWriteIntent?> IntentAsync(string searchId, CancellationToken ct) => store.GetIntentAsync(searchId, ct);

    public async Task CompleteAsync(SettledSearch settled, int? revision, Func<Task> beforeWrite, CancellationToken ct)
    {
        var run = settled.Run with
        {
            Status = SearchRunStatus.Completed,
            Problem = null,
            CompletedAt = clock.GetUtcNow(),
            Revision = revision,
            Results = [.. settled.Run.Results!.Select(r => settled.Settled.TryGetValue(r, out var s) ? s : r)],
        };
        await beforeWrite().ConfigureAwait(false);
        await store.SaveAsync(run, ct).ConfigureAwait(false);
        Observe(run);
        await ReleaseAsync(run.SearchId, settled.Kept, ct).ConfigureAwait(false);
    }

    public static JobOutcome? Outcome(Exception e) => e switch
    {
        WebSearchRejectedException => new JobOutcome.DeadLetter(BatchService.ExceptionCode(e)),
        WebSearchProviderFaultException => new JobOutcome.DeadLetter(WebSearchCodes.ProviderFault),
        _ => null,
    };

    // A failed release never fails or retries the run: the one-day bound removes what it leaves.
    private async Task ReleaseAsync(string searchId, IReadOnlyList<SearchResult> kept, CancellationToken ct)
    {
        try
        {
            await pages.ReleaseAsync([.. kept.Select(r => r.PageId!.Value)], ct).ConfigureAwait(false);
        }
#pragma warning disable CA1031 // whatever the release met, the run has ended and stays so
        catch (Exception e)
#pragma warning restore CA1031
        {
            releaseFailed?.Invoke(searchId, e.GetType().Name);
        }
    }

    private void Observe(SearchRun run) =>
        observe?.Invoke(run.SearchId, run.Status, run.Queries?.Count(q => q.Outcome == SearchQueryOutcome.Sent) ?? 0,
            run.Results?.Count(r => r.Outcome == SearchResultOutcome.Kept) ?? 0);
}

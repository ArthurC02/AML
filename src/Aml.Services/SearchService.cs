using System.Text.Json;
using Aml.Contracts;
using Aml.Core.Cases;
using Aml.Core.Pages;
using Aml.Services.Ports;

namespace Aml.Services;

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
        CasePageReanalysis.ValidateWaits(MaxWait, PageWait, batchTimeout, "Search");
        // A run's kept pages are all read in one wait.
        if (PageWait > TimeSpan.Zero && MaxQueries * SearchQueries.ResultsPerQuery > IReceivedPages.MaxWaitedPageIds)
            throw new InvalidOperationException($"Search:MaxQueries may keep more pages than one wait reads ({IReceivedPages.MaxWaitedPageIds}): lower it to "
                + $"{IReceivedPages.MaxWaitedPageIds / SearchQueries.ResultsPerQuery} at most, or set Search:PageWaitSeconds to 0.");
        _ = Entries();
    }
}

/// <summary>Never a query text or a name.</summary>
public delegate void SearchObserver(string searchId, SearchRunStatus status, int queriesSent, int pagesKept);

/// <summary>The grounding search, on the bank host in either mode (external-sources.md#grounding-search-source-3).</summary>
public sealed class SearchService(ISearchStore store, ICaseStore cases, CaseService analyses, IReceivedPages pages,
    Func<IReadOnlyDictionary<string, string>, CaseInput> readCase, SearchOptions options, TimeProvider clock,
    IWebSearch? search = null, SearchObserver? observe = null, Action<string, string>? releaseFailed = null)
{
    public const string SearchWeb = "SEARCH_WEB";

    private readonly IReadOnlyList<string> entries = options.Entries();

    public bool Configured => search is not null;

    public async Task<SearchRun?> SubmitAsync(string caseId, CancellationToken ct)
    {
        if (!Configured) throw new InvalidOperationException("No web search provider is configured.");
        if (await cases.GetAsync(caseId, ct).ConfigureAwait(false) is not { CurrentRevision: > 0 }) return null;
        var searchId = Guid.NewGuid().ToString();
        var job = new NewJob(Guid.CreateVersion7().ToString(), SearchWeb, Guid.CreateVersion7().ToString(), $"{SearchWeb}:{searchId}",
            JsonSerializer.Serialize(new SearchJob(searchId), CaseJson.Options));
        var run = new SearchRun(searchId, caseId, SearchRunStatus.Queued, null, job.JobId, job.BatchId, clock.GetUtcNow());
        await store.QueueAsync(run, job, ct).ConfigureAwait(false);
        observe?.Invoke(searchId, run.Status, 0, 0);
        return run;
    }

    /// <summary>Revision null: none written.</summary>
    public async Task<(string CaseId, int? Revision)> RunAsync(SearchJob job, Func<Task> beforeWrite, bool lastAttempt, CancellationToken ct)
    {
        using var activity = AmlTelemetry.Source.StartActivity("SearchWeb");
        activity?.SetTag("aml.search_id", job.SearchId);
        var run = await store.GetAsync(job.SearchId, ct).ConfigureAwait(false) ?? throw new InvalidOperationException($"Search {job.SearchId} is not stored");
        if (run.Status == SearchRunStatus.Completed) return (run.CaseId, run.Revision);
        var (basis, files) = await CasePageReanalysis.ReadCaseAsync(cases, run.CaseId, ct).ConfigureAwait(false);
        if (run.SearchedAt is null)
        {
            run = await SearchAsync(run, readCase(files), ct).ConfigureAwait(false);
            await beforeWrite().ConfigureAwait(false);
            await store.SaveAsync(run, ct).ConfigureAwait(false);
            Observe(run);
        }

        var kept = run.Results!.Where(r => r.Outcome == SearchResultOutcome.Kept).ToList();
        var waitOver = clock.GetUtcNow() >= run.SearchedAt!.Value + options.MaxWait;
        var found = await CasePageReanalysis.SettleAsync(pages, kept.Select(r => r.PageId!), waitOver ? TimeSpan.Zero : options.PageWait, ct).ConfigureAwait(false);
        // Past the wait each is read as it stands: whether it was queued again after the search decides whether it is waited for.
        var pending = kept.Select(r => r.PageId!).Where(id => !found.ContainsKey(id)).Distinct(StringComparer.Ordinal).ToList();
        if (waitOver)
            foreach (var id in pending) found[id] = await pages.GetAsync(id, ct).ConfigureAwait(false);
        // A kept page gone since (released by another run, or past the one-day bound) is submitted again and waited for even
        // past MaxWait, as is any page queued again after the search: it had settled before it went. Its own FETCH_PAGE job,
        // which ends within its retries, bounds that wait.
        var gone = kept.Where(r => found.TryGetValue(r.PageId!, out var page) && page is null).ToList();
        if (gone.Count > 0)
        {
            await pages.SubmitAsync([.. gone.Select(SearchFilter.Canonical)], transient: true, ct).ConfigureAwait(false);
            throw new PagesPendingException(BatchService.SearchPagesPending);
        }
        if (!waitOver && pending.Count > 0) throw new PagesPendingException(BatchService.SearchPagesPending);
        var read = kept.Select(r => found[r.PageId!]).ToList();
        var requeued = read.Select(p => p!.RequestedAt > run.SearchedAt!.Value).ToList();
        if (read.Select((p, i) => p is { Status: PageStatus.Pending } && (!waitOver || requeued[i])).Any(wait => wait)) throw new PagesPendingException(BatchService.SearchPagesPending);
        var settled = kept.Zip(read).ToDictionary(x => x.First, x => FoundPages.Settle(x.First, x.Second!, entries, waitOver));
        var pinned = kept.Zip(read).Where(x => settled[x.First].Use == PageOutcome.Pinned).Select(x => x.Second!).ToList();

        // A page the Case already names as a received page stays that (SOURCE_PAGE); pages already in the input as they are write no revision.
        var updated = new Dictionary<string, string>(files);
        foreach (var page in pinned.Where(p => !files.ContainsKey(PageSnapshots.FileName(p.PageId))))
            updated[PageSnapshots.FoundFileName(page.PageId)] = PageSnapshots.Write(page);
        var revision = await CasePageReanalysis.ReanalyzeAsync(analyses, readCase, basis, files, updated, beforeWrite, lastAttempt, ct).ConfigureAwait(false);

        run = run with
        {
            Status = SearchRunStatus.Completed,
            Problem = null,
            CompletedAt = clock.GetUtcNow(),
            Revision = revision,
            Results = [.. run.Results!.Select(r => settled.TryGetValue(r, out var s) ? s : r)],
        };
        await beforeWrite().ConfigureAwait(false);
        await store.SaveAsync(run, ct).ConfigureAwait(false);
        Observe(run);
        await ReleaseAsync(run.SearchId, kept, ct).ConfigureAwait(false);
        return (run.CaseId, revision);
    }

    // A failed release never fails or retries the run: the one-day bound removes what it leaves.
    private async Task ReleaseAsync(string searchId, IReadOnlyList<SearchResult> kept, CancellationToken ct)
    {
        try
        {
            await pages.ReleaseAsync([.. kept.Select(r => r.PageId!)], ct).ConfigureAwait(false);
        }
#pragma warning disable CA1031 // whatever the release met, the run has ended and stays so
        catch (Exception e)
#pragma warning restore CA1031
        {
            releaseFailed?.Invoke(searchId, e.GetType().Name);
        }
    }

    // Only the queries' text leaves, to the provider.
    private async Task<SearchRun> SearchAsync(SearchRun run, CaseInput input, CancellationToken ct)
    {
        var queries = SearchQueries.Build(input.Subject.Names, input.Subject.IsEntity, options.MaxQueries).ToList();
        var found = new List<(int, IReadOnlyList<WebSearchResult>)>();
        for (var i = 0; i < queries.Count; i++)
        {
            if (queries[i].Outcome != SearchQueryOutcome.Sent) continue;
            var answer = await search!.SearchAsync(queries[i].Text, SearchQueries.ResultsPerQuery, ct).ConfigureAwait(false);
            found.Add((i + 1, answer.Results));
            // Kept with the query for display beside its results, as the provider requires.
            queries[i] = queries[i] with { SearchSuggestions = answer.SearchSuggestions };
        }
        var filtered = SearchFilter.Filter(found, entries).ToList();
        var submitted = new Queue<PageReceipt>(await pages.SubmitAsync(
            [.. filtered.Where(r => r.Outcome == SearchResultOutcome.Kept).Select(SearchFilter.Canonical)], transient: true, ct).ConfigureAwait(false));
        var results = filtered.Select(r => r.Outcome == SearchResultOutcome.Kept ? r with { PageStatus = submitted.Dequeue().Status } : r).ToList();
        return run with
        {
            Status = SearchRunStatus.Waiting,
            Problem = null,
            CompletedAt = null,
            Provider = search!.Provider,
            SearchedAt = clock.GetUtcNow(),
            Queries = queries,
            Results = results,
        };
    }

    private void Observe(SearchRun run) =>
        observe?.Invoke(run.SearchId, run.Status, run.Queries?.Count(q => q.Outcome == SearchQueryOutcome.Sent) ?? 0,
            run.Results?.Count(r => r.Outcome == SearchResultOutcome.Kept) ?? 0);
}

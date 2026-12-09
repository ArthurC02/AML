using System.Text.Json;
using Aml.Core.Cases;
using Aml.Core.Pages;
using Aml.Services.Ports;

namespace Aml.Services;

/// <summary>The SEARCH_WEB job's payload: the search id only, never a name or anything else of the customer.</summary>
public sealed record SearchJob(string SearchId);

/// <summary>Search:* settings (external-sources.md#grounding-search-source-3).</summary>
public sealed record SearchOptions
{
    /// <summary>Queries built per subject at most (Search:MaxQueries).</summary>
    public int MaxQueries { get; init; } = 4;

    /// <summary>Hosts whose results are kept (Search:AllowedHosts): an exact host, or a leading-dot entry for every host under
    /// it. Empty: nothing is kept. The content is the maintainers' (open).</summary>
    public IReadOnlyList<string> AllowedHosts { get; init; } = [];

    /// <summary>How long after its search a run waits for its pages (Search:MaxWaitMinutes); then it completes with the pages
    /// settled, the others PAGE_NOT_SETTLED.</summary>
    public TimeSpan MaxWait { get; init; } = TimeSpan.FromMinutes(60);

    /// <summary>How long one attempt of the job waits for its kept pages to settle before it defers itself
    /// (Search:PageWaitSeconds). 30 s: a page's fetch and reading mostly end within it, so most runs complete in their first
    /// attempt, and under the default Batch:Timeout (2 min) it leaves the attempt time for its queries and the re-analysis.
    /// Its bounds are every page-waiting job's (<see cref="CasePageReanalysis.ValidateWaits"/>).</summary>
    public TimeSpan PageWait { get; init; } = TimeSpan.FromSeconds(30);

    /// <summary>The allowlist as matched (<see cref="SearchFilter.Entry"/>); an entry that is no host name stops the start.</summary>
    public IReadOnlyList<string> Entries() =>
        [.. AllowedHosts.Select(h => SearchFilter.Entry(h) ?? throw new InvalidOperationException($"Search:AllowedHosts holds '{h}', which is no host name."))];

    /// <param name="batchTimeout">Batch:Timeout, the deadline of one attempt of the job.</param>
    public void Validate(TimeSpan batchTimeout)
    {
        if (MaxQueries < 0) throw new InvalidOperationException("Search:MaxQueries must not be negative.");
        CasePageReanalysis.ValidateWaits(MaxWait, PageWait, batchTimeout, "Search");
        // A run keeps at most MaxQueries × ResultsPerQuery pages, all read in one wait (IReceivedPages.MaxWaitedPageIds).
        if (PageWait > TimeSpan.Zero && MaxQueries * SearchQueries.ResultsPerQuery > IReceivedPages.MaxWaitedPageIds)
            throw new InvalidOperationException($"Search:MaxQueries may keep more pages than one wait reads ({IReceivedPages.MaxWaitedPageIds}): lower it to "
                + $"{IReceivedPages.MaxWaitedPageIds / SearchQueries.ResultsPerQuery} at most, or set Search:PageWaitSeconds to 0.");
        _ = Entries();
    }
}

/// <summary>Told each time a search run changes state, so the host can log it: the search id, the status, the queries sent and
/// the pages kept. Never a query text or a name.</summary>
public delegate void SearchObserver(string searchId, SearchRunStatus status, int queriesSent, int pagesKept);

/// <summary>
/// The grounding search (external-sources.md#grounding-search-source-3), on the bank host in either mode: a run is queued with
/// its SEARCH_WEB job; the job builds the queries from the Case's subject, asks the provider (<see cref="IWebSearch"/>: this
/// host's own, or the platform's searchWeb with Platform:Url), filters the results, queues or reuses the kept pages through
/// <see cref="IReceivedPages"/> as transient (a page stored is reused as the reuse rule says: a kept page READ whatever its
/// age, any other outcome fetched within a day; platform-contract.md, reuse), waits for them up to
/// <see cref="SearchOptions.PageWait"/> an attempt and defers itself for those still PENDING after it, then
/// re-analyses the Case with the pages the found-page gate lets through (<see cref="FoundPages.Use"/>) as a new revision,
/// and releases the pages it submitted: the revision holds what it pinned.
/// </summary>
/// <param name="search">The provider; none composed: <see cref="Configured"/> is false and no search is queued or run.</param>
/// <param name="releaseFailed">Told the search id and the exception type of a release that failed (the host logs it).</param>
public sealed class SearchService(ISearchStore store, ICaseStore cases, CaseService analyses, IReceivedPages pages,
    Func<IReadOnlyDictionary<string, string>, CaseInput> readCase, SearchOptions options, TimeProvider clock,
    IWebSearch? search = null, SearchObserver? observe = null, Action<string, string>? releaseFailed = null)
{
    public const string SearchWeb = "SEARCH_WEB";

    private readonly IReadOnlyList<string> entries = options.Entries();

    public bool Configured => search is not null;

    /// <summary>A new run (QUEUED) with its job, or null when the Case is unknown or has no analysis yet. Each call is a new run.</summary>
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

    /// <summary>
    /// One attempt of a SEARCH_WEB job: searches once (a run not yet searched), then settles the pages kept. Throws
    /// <see cref="PagesPendingException"/> (SEARCH_PAGES_PENDING) while a kept page is still PENDING after the attempt's wait (<see cref="SearchOptions.PageWait"/>) and the run is within <see cref="SearchOptions.MaxWait"/>
    /// of its search (the job defers itself); past it, the pages still PENDING are PAGE_NOT_SETTLED. The Case, its input, the
    /// pages and the re-analysis go through the routine both page-waiting jobs share (<see cref="CasePageReanalysis"/>). Returns
    /// the Case and the revision this run wrote, null when it wrote none (no page pinned, or every pinned page already in the
    /// input as it is).
    /// </summary>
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
        // The kept pages as they settle, waited for up to PageWait while the run may still wait (past MaxWait a page still
        // PENDING is not waited for in this attempt: it is read as it stands, below); nothing is settled until the read has
        // ended whole.
        var waitOver = clock.GetUtcNow() >= run.SearchedAt!.Value + options.MaxWait;
        var found = await CasePageReanalysis.SettleAsync(pages, kept.Select(r => r.PageId!), waitOver ? TimeSpan.Zero : options.PageWait, ct).ConfigureAwait(false);
        // Still PENDING after the attempt's wait: the job defers itself while the run may wait (below, once the pages gone are
        // submitted again); past it each is read as it stands, since whether it was queued again after the search decides
        // whether it is waited for further.
        var pending = kept.Select(r => r.PageId!).Where(id => !found.ContainsKey(id)).Distinct(StringComparer.Ordinal).ToList();
        if (waitOver)
            foreach (var id in pending) found[id] = await pages.GetAsync(id, ct).ConfigureAwait(false);
        // A kept page gone since it was submitted (another run released it, or the one-day bound removed it) is a page not yet
        // read: submitted again. It is waited for even past MaxWait, as is any page queued again after this run's search (by
        // this attempt or an earlier one, or by another run that found it gone): it had settled before it went. A page PENDING
        // all along still ends PAGE_NOT_SETTLED once the wait is over. What bounds the longer wait is the page's own FETCH_PAGE
        // job, which ends within its retries; the page is queued again only when another run releases it in between (once per
        // such run) or on a later day.
        // The pages gone are submitted again in one call, and the job waits for them: the next attempt reads them by id, each
        // requested after the search.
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

        // A page the Case already names as a received page stays that (SOURCE_PAGE); every other is pinned as found. Pages
        // already in the input as they are now (a retry after this run's revision, or an earlier run's) write no revision.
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

    // The pages this run submitted as transient, released once it has ended: what it pinned is with the Case now. A failed
    // release never fails or retries the run (the one-day bound removes what it leaves); it is told by its exception's type only.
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

    // The queries of the Case's subject, each SENT one asked of the provider, the results filtered, and each kept page queued
    // or reused; the run WAITING. Only the queries' text leaves, to the provider.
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
        // Every kept page submitted in one call, answered in the results' order.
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

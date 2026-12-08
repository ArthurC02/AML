using System.Text.Json;
using Aml.Core.Cases;
using Aml.Core.Pages;
using Aml.Core.Ports;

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

    /// <summary>One provider call's timeout (Search:TimeoutSeconds).</summary>
    public TimeSpan Timeout { get; init; } = TimeSpan.FromSeconds(10);

    /// <summary>How long after its search a run waits for its pages (Search:MaxWaitMinutes); then it completes with the pages
    /// settled, the others PAGE_NOT_SETTLED.</summary>
    public TimeSpan MaxWait { get; init; } = TimeSpan.FromMinutes(60);

    /// <summary>The allowlist as matched (<see cref="SearchFilter.Entry"/>); an entry that is no host name stops the start.</summary>
    public IReadOnlyList<string> Entries() =>
        [.. AllowedHosts.Select(h => SearchFilter.Entry(h) ?? throw new InvalidOperationException($"Search:AllowedHosts holds '{h}', which is no host name."))];

    public void Validate()
    {
        if (MaxQueries < 0) throw new InvalidOperationException("Search:MaxQueries must not be negative.");
        if (Timeout <= TimeSpan.Zero) throw new InvalidOperationException("Search:TimeoutSeconds must be above zero.");
        if (MaxWait <= TimeSpan.Zero) throw new InvalidOperationException("Search:MaxWaitMinutes must be above zero.");
        _ = Entries();
    }
}

/// <summary>Told each time a search run changes state, so the host can log it: the search id, the status, the queries sent and
/// the pages kept. Never a query text or a name.</summary>
public delegate void SearchObserver(string searchId, SearchRunStatus status, int queriesSent, int pagesKept);

/// <summary>
/// The grounding search (external-sources.md#grounding-search-source-3), one-application mode: a run is queued with its
/// SEARCH_WEB job; the job builds the queries from the Case's subject, asks the provider, filters the results, queues or reuses
/// the kept pages (a page read within <see cref="PageService.MaxAge"/> is reused), waits for them by deferring itself, then
/// re-analyses the Case with the pages the found-page gate lets through (<see cref="FoundPages.Use"/>) as a new revision.
/// </summary>
/// <param name="search">The provider; none composed: <see cref="Configured"/> is false and no search is queued or run.</param>
public sealed class SearchService(ISearchStore store, ICaseStore cases, CaseService analyses, IReceivedPages pages,
    Func<IReadOnlyDictionary<string, string>, CaseInput> readCase, SearchOptions options, TimeProvider clock,
    IWebSearch? search = null, SearchObserver? observe = null)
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
    /// <see cref="SearchPagesPendingException"/> while a kept page is PENDING and the run is within <see cref="SearchOptions.MaxWait"/>
    /// of its search (the job defers itself); past it, the pages still PENDING are PAGE_NOT_SETTLED. The Case is read before its
    /// input, so a revision written between the two reads takes this run's number and the write is refused
    /// (<see cref="CaseInputSupersededException"/>, the job runs again on the newer input). Returns the Case and the revision
    /// this run wrote, null when it wrote none (no page pinned, or every pinned page already in the input as it is).
    /// </summary>
    public async Task<(string CaseId, int? Revision)> RunAsync(SearchJob job, Func<Task> beforeWrite, bool lastAttempt, CancellationToken ct)
    {
        using var activity = AmlTelemetry.Source.StartActivity("SearchWeb");
        activity?.SetTag("aml.search_id", job.SearchId);
        var run = await store.GetAsync(job.SearchId, ct).ConfigureAwait(false) ?? throw new InvalidOperationException($"Search {job.SearchId} is not stored");
        if (run.Status == SearchRunStatus.Completed) return (run.CaseId, run.Revision);
        var basis = await cases.GetAsync(run.CaseId, ct).ConfigureAwait(false) ?? throw new InvalidOperationException($"Search {job.SearchId}: its Case is not stored");
        var files = await cases.LatestInputAsync(run.CaseId, ct).ConfigureAwait(false) ?? throw new InvalidOperationException($"Search {job.SearchId}: its Case has no stored input");
        if (run.SearchedAt is null)
        {
            run = await SearchAsync(run, readCase(files), ct).ConfigureAwait(false);
            await beforeWrite().ConfigureAwait(false);
            await store.SaveAsync(run, ct).ConfigureAwait(false);
            Observe(run);
        }

        var kept = run.Results!.Where(r => r.Outcome == SearchResultOutcome.Kept).ToList();
        var read = await pages.GetAllAsync([.. kept.Select(r => r.PageId!)], ct).ConfigureAwait(false);
        var waitOver = clock.GetUtcNow() >= run.SearchedAt!.Value + options.MaxWait;
        if (!waitOver && read.Any(p => p is { Status: PageStatus.Pending })) throw new SearchPagesPendingException();
        var settled = kept.Zip(read).ToDictionary(x => x.First, x => FoundPages.Settle(x.First,
            x.Second ?? throw new InvalidOperationException($"Search {job.SearchId}: a page it kept is not stored"), entries, waitOver));
        var pinned = kept.Zip(read).Where(x => settled[x.First].Use == FoundPageUse.Pinned).Select(x => x.Second!).ToList();

        // A page the Case already names as a received page stays that (SOURCE_PAGE); every other is pinned as found. Pages
        // already in the input as they are now (a retry after this run's revision, or an earlier run's) write no revision.
        var updated = new Dictionary<string, string>(files);
        foreach (var page in pinned.Where(p => !files.ContainsKey(PageSnapshots.FileName(p.PageId))))
            updated[PageSnapshots.FoundFileName(page.PageId)] = PageSnapshots.Write(page);
        int? revision = updated.Count == files.Count && updated.All(f => files.TryGetValue(f.Key, out var v) && v == f.Value) ? null
            : (await analyses.ReanalyzeOnAsync(basis, readCase(updated), ct, updated, beforeWrite, writeIfStageAnswerMissing: lastAttempt).ConfigureAwait(false)).CurrentRevision;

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
        return (run.CaseId, revision);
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
            var answer = await search!.SearchAsync(queries[i].Text, SearchQueries.ResultsPerQuery, options.Timeout, ct).ConfigureAwait(false);
            found.Add((i + 1, answer.Results));
            // Kept with the query for display beside its results, as the provider requires.
            queries[i] = queries[i] with { SearchSuggestions = answer.SearchSuggestions };
        }
        var results = new List<SearchResult>();
        foreach (var r in SearchFilter.Filter(found, entries))
        {
            if (r.Outcome != SearchResultOutcome.Kept) { results.Add(r); continue; }
            var (page, _) = await pages.SubmitAsync(SearchFilter.Canonical(r), ct).ConfigureAwait(false);
            results.Add(r with { PageStatus = page.Status });
        }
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

/// <summary>A kept page of a search run is still PENDING: the SEARCH_WEB job defers itself (SEARCH_PAGES_PENDING, its attempt
/// given back) and looks again after the retry delay.</summary>
public sealed class SearchPagesPendingException : Exception
{
    public SearchPagesPendingException() : base("A page the search kept is still being fetched") { }

    public SearchPagesPendingException(string message) : base(message) { }

    public SearchPagesPendingException(string message, Exception inner) : base(message, inner) { }
}

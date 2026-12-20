using System.Text.Json;
using Aml.Contracts.Json;
using Aml.Core.PartiesAndLists.Parties;
using Aml.Core.Search;
using Aml.Core.SharedKernel.Ids;
using Aml.Services.Jobs;
using Aml.Services.Ports;

namespace Aml.Services.Search;

/// <summary>The SEARCH_WEB job's payload: never a name or anything else of the customer.</summary>
public sealed record SearchJob(SearchId SearchId);

/// <summary>Never a query text or a name.</summary>
public delegate void SearchObserver(SearchId searchId, SearchRunStatus status, int queriesSent, int pagesKept);

/// <summary>The grounding search, on the bank host in either mode (external-sources.md#grounding-search-source-3).</summary>
public sealed class SearchService(ISearchStore store, KeptPages pages, SearchOptions options, TimeProvider clock,
    IWebSearch? search = null, SearchObserver? observe = null)
{
    public bool Configured => search is not null;

    public async Task<SearchRun> QueueAsync(CaseId caseId, CancellationToken ct)
    {
        if (!Configured) throw new InvalidOperationException("No web search provider is configured.");
        var searchId = new SearchId(Guid.NewGuid().ToString());
        var job = new NewJob(new JobId(Guid.CreateVersion7().ToString()), JobTypes.SearchWeb, new BatchId(Guid.CreateVersion7().ToString()), new IdempotencyKey($"{JobTypes.SearchWeb}:{searchId}"),
            JsonSerializer.Serialize(new SearchJob(searchId), AmlJson.Options));
        var run = new SearchRun(searchId, caseId, SearchRunStatus.Queued, null, job.JobId, job.BatchId, clock.GetUtcNow());
        await store.QueueAsync(run, job, ct).ConfigureAwait(false);
        observe?.Invoke(searchId, run.Status, 0, 0);
        return run;
    }

    public async Task<SearchRun> GetAsync(SearchId searchId, CancellationToken ct) =>
        await store.GetAsync(searchId, ct).ConfigureAwait(false) ?? throw new InvalidOperationException($"Search {searchId} is not stored");

    /// <summary>A run searched already is returned as it is. Only the queries' text leaves, to the provider.</summary>
    public async Task<SearchRun> SearchOnceAsync(SearchRun run, Func<ScreenedSubject> subject, Func<Task> beforeWrite, CancellationToken ct)
    {
        if (run.SearchedAt is not null) return run;
        var screened = subject();
        var queries = SearchQueries.Build(screened.Names, screened.IsEntity, options.MaxQueries).ToList();
        var found = await SendAsync(queries, ct).ConfigureAwait(false);
        var results = await pages.KeepAsync(found, ct).ConfigureAwait(false);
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

    public async Task SaveIntentAsync(SearchId searchId, SearchWriteIntent intent, Func<Task> beforeWrite, CancellationToken ct)
    {
        await beforeWrite().ConfigureAwait(false);
        await store.SaveIntentAsync(searchId, intent, ct).ConfigureAwait(false);
    }

    public Task<SearchWriteIntent?> IntentAsync(SearchId searchId, CancellationToken ct) => store.GetIntentAsync(searchId, ct);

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
        await pages.ReleaseAsync(run.SearchId, settled.Kept, ct).ConfigureAwait(false);
    }

    public static JobOutcome? Outcome(Exception e) => e switch
    {
        WebSearchRejectedException => new JobOutcome.DeadLetter(JobOutcome.ExceptionCode(e)),
        WebSearchProviderFaultException => new JobOutcome.DeadLetter(WebSearchCodes.ProviderFault),
        _ => null,
    };

    private void Observe(SearchRun run) =>
        observe?.Invoke(run.SearchId, run.Status, run.Queries?.Count(q => q.Outcome == SearchQueryOutcome.Sent) ?? 0,
            run.Results?.Count(r => r.Outcome == SearchResultOutcome.Kept) ?? 0);
}

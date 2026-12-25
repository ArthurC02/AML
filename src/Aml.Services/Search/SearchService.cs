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

    /// <summary>Stored before its pages are submitted, so a failed submit repeats no paid query carrying the subject's name.</summary>
    public async Task<SearchRun> SearchOnceAsync(SearchRun run, Func<ScreenedSubject> subject, JobAttempt attempt, CancellationToken ct)
    {
        if (run.SearchedAt is null)
        {
            run = await SearchedAsync(run, subject(), ct).ConfigureAwait(false);
            await SaveAsync(run, attempt, ct).ConfigureAwait(false);
            Observe(run);
        }
        if (KeptPages.Submitted(run)) return run;
        var results = await pages.SubmitAsync(run.Results!, ct).ConfigureAwait(false);
        // The wait for the pages counts from their submit: a page requested after SearchedAt is one queued again.
        run = run with { Status = SearchRunStatus.Waiting, Problem = null, CompletedAt = null, SearchedAt = clock.GetUtcNow(), Results = results };
        await SaveAsync(run, attempt, ct).ConfigureAwait(false);
        return run;
    }

    private async Task<SearchRun> SearchedAsync(SearchRun run, ScreenedSubject screened, CancellationToken ct)
    {
        var queries = SearchQueries.Build(screened.Names, screened.IsEntity, options.MaxQueries).ToList();
        var found = await SendAsync(queries, ct).ConfigureAwait(false);
        return run with
        {
            Status = SearchRunStatus.Waiting,
            Problem = null,
            CompletedAt = null,
            Provider = search!.Provider,
            SearchedAt = clock.GetUtcNow(),
            Queries = queries,
            Results = pages.Filter(found),
        };
    }

    private async Task SaveAsync(SearchRun run, JobAttempt attempt, CancellationToken ct)
    {
        await attempt.BeforeWrite().ConfigureAwait(false);
        if (!await store.SaveAsync(run, attempt.LeaseOwner, ct).ConfigureAwait(false)) throw LeaseLost(run.SearchId);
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

    public async Task SaveIntentAsync(SearchId searchId, SearchWriteIntent intent, JobAttempt attempt, CancellationToken ct)
    {
        await attempt.BeforeWrite().ConfigureAwait(false);
        if (!await store.SaveIntentAsync(searchId, intent, attempt.LeaseOwner, ct).ConfigureAwait(false)) throw LeaseLost(searchId);
    }

    private static InvalidOperationException LeaseLost(SearchId searchId) => new($"Search {searchId}: its job lost its lease");

    public Task<SearchWriteIntent?> IntentAsync(SearchId searchId, CancellationToken ct) => store.GetIntentAsync(searchId, ct);

    public async Task CompleteAsync(SettledSearch settled, int? revision, JobAttempt attempt, CancellationToken ct)
    {
        var run = settled.Run with
        {
            Status = SearchRunStatus.Completed,
            Problem = null,
            CompletedAt = clock.GetUtcNow(),
            Revision = revision,
            Results = [.. settled.Run.Results!.Select(r => settled.Settled.TryGetValue(r, out var s) ? s : r)],
        };
        await SaveAsync(run, attempt, ct).ConfigureAwait(false);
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

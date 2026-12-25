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

public sealed class SearchService(ISearchStore store, SearchOptions options, TimeProvider clock,
    IGroundingSearch? search = null, SearchObserver? observe = null)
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

    /// <summary>Stored after each query, so a failed attempt repeats no answered one: a query is paid for, and carries the subject's
    /// name. SearchedAt, from which the wait for the pages counts, is set once none is left.</summary>
    public async Task<SearchRun> SearchOnceAsync(SearchRun run, Func<ScreenedSubject> subject, JobAttempt attempt, CancellationToken ct)
    {
        if (run.SearchedAt is not null) return run;
        var screened = subject();
        run = run with { Problem = null, CompletedAt = null, Provider = search!.Provider, Queries = run.Queries ?? [], Results = run.Results ?? [], AllowedHosts = run.AllowedHosts ?? [] };
        foreach (var query in SearchQueries.Build(screened.Names, screened.IsEntity, options.MaxQueries).ExceptBy(run.Queries!.Select(q => q.Text), q => q.Text).ToList())
        {
            run = await AskedAsync(run, query, attempt, ct).ConfigureAwait(false);
            await SaveAsync(run, attempt, ct).ConfigureAwait(false);
        }
        run = run with { Status = SearchRunStatus.Waiting, SearchedAt = clock.GetUtcNow() };
        await SaveAsync(run, attempt, ct).ConfigureAwait(false);
        Observe(run);
        return run;
    }

    private async Task<SearchRun> AskedAsync(SearchRun run, SearchQuery query, JobAttempt attempt, CancellationToken ct)
    {
        if (query.Outcome != SearchQueryOutcome.Sent) return run with { Queries = [.. run.Queries!, query] };
        await attempt.BeforeWrite().ConfigureAwait(false);
        var answer = await search!.SearchAsync(query.Text, SearchQueries.ResultsPerQuery, ct).ConfigureAwait(false);
        return run with
        {
            // The suggestions are kept with the query for display beside its results, as the provider requires.
            Queries = [.. run.Queries!, query with { SearchSuggestions = answer.SearchSuggestions }],
            Results = SearchFilter.Joined(run.Results!, run.Queries!.Count + 1, answer.Results),
            AllowedHosts = [.. run.AllowedHosts!.Union(answer.AllowedHosts, StringComparer.Ordinal)],
        };
    }

    private async Task SaveAsync(SearchRun run, JobAttempt attempt, CancellationToken ct)
    {
        await attempt.BeforeWrite().ConfigureAwait(false);
        if (!await store.SaveAsync(run, attempt.LeaseOwner, ct).ConfigureAwait(false)) throw LeaseLost(run.SearchId);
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
        };
        await SaveAsync(run, attempt, ct).ConfigureAwait(false);
        Observe(run);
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

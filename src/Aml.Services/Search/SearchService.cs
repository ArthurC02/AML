using System.Text.Json;
using Aml.Contracts.Json;
using Aml.Core.PartiesAndLists.Parties;
using Aml.Core.Search;
using Aml.Core.SharedKernel;
using Aml.Core.SharedKernel.Ids;
using Aml.Services.Jobs;
using Aml.Services.Ports;

namespace Aml.Services.Search;

public sealed record SearchJob(SearchId SearchId);

public sealed record SearchProgress(SearchId SearchId, SearchRunStatus Status, int QueriesSent, int PagesAllowed)
{
    public static SearchProgress Of(SearchRun run) =>
        new(run.SearchId, run.Status, run.Queries?.Count(q => q.Outcome == SearchQueryOutcome.Sent) ?? 0, run.Results?.Count(r => r.Outcome == SearchResultOutcome.Allowed) ?? 0);
}

public delegate void SearchObserver(SearchProgress progress);

[method: System.Diagnostics.CodeAnalysis.SuppressMessage("Design", "AML0023", Justification = "Injected: store, options, the wait, clock, provider and progress log")]
public sealed class SearchService(ISearchStore store, SearchOptions options, SourceWait wait, TimeProvider clock,
    IGroundingSearch search, SearchObserver? observe = null)
{
    public async Task<SearchRun> QueueAsync(SearchId searchId, CaseId caseId, CancellationToken ct)
    {
        if (await store.GetAsync(searchId, ct).ConfigureAwait(false) is { } queued) return queued;
        var job = new NewJob(new JobId(Guid.CreateVersion7().ToString()), JobTypes.SearchWeb, new IdempotencyKey($"{JobTypes.SearchWeb}:{searchId}"),
            JsonSerializer.Serialize(new SearchJob(searchId), AmlJson.Options), caseId);
        var run = new SearchRun(searchId, caseId, SearchRunStatus.Queued, null, job.JobId, clock.GetUtcNow());
        await store.QueueAsync(run, job, ct).ConfigureAwait(false);
        Observe(run);
        return run;
    }

    public async Task<SearchRun> GetAsync(SearchId searchId, CancellationToken ct) =>
        await store.GetAsync(searchId, ct).ConfigureAwait(false) ?? throw new InvalidOperationException($"Search {searchId} is not stored");

    public async Task<SearchRun> SearchOnceAsync(SearchRun run, Func<ScreenedSubject> subject, JobAttempt attempt, CancellationToken ct)
    {
        if (run.SearchedAt is not null) return run;
        var screened = subject();
        run = run with { Problem = null, CompletedAt = null, Provider = search.Provider, Queries = run.Queries ?? [], Results = run.Results ?? [], AllowedHosts = run.AllowedHosts ?? [] };
        foreach (var query in SearchQueries.Build(screened.Names, SearchQueries.ListsFor(screened.IsEntity), options.MaxQueries).ExceptBy(run.Queries!.Select(q => q.Text), q => q.Text).ToList())
        {
            run = query.Outcome == SearchQueryOutcome.Sent ? await AskedAsync(run, query, attempt, ct).ConfigureAwait(false) : run.With(query);
            await SaveAsync(run, attempt, ct).ConfigureAwait(false);
        }
        run = run with { Status = SearchRunStatus.Waiting, SearchedAt = clock.GetUtcNow() };
        await SaveAsync(run, attempt, ct).ConfigureAwait(false);
        Observe(run);
        return run;
    }

    private async Task<SearchRun> AskedAsync(SearchRun run, SearchQuery query, JobAttempt attempt, CancellationToken ct)
    {
        if (run.GivenUpFor() is { } earlier) return run.With(query with { Outcome = earlier });
        await attempt.BeforeWrite().ConfigureAwait(false);
        try
        {
            return Answered(run, query, await search.SearchAsync(query.Text, SearchQueries.ResultsPerQuery, ct).ConfigureAwait(false));
        }
        catch (WebSearchRejectedException)
        {
            return run.With(query with { Outcome = SearchQueryOutcome.ProviderRefused });
        }
        catch (Exception e) when (Unavailable(e) is not null && !run.Answered() && wait.GoesOnAfter(clock.GetUtcNow() - run.RequestedAt))
        {
            throw wait.Awaited(clock.GetUtcNow() - run.RequestedAt, Unavailable(e)!.Value.Code, (e as WebSearchQuotaSpentException)?.RetryAfter ?? TimeSpan.Zero);
        }
        catch (Exception e) when (Unavailable(e) is not null && (attempt.LastAttempt || !run.Answered()))
        {
            return run.With(query with { Outcome = Unavailable(e)!.Value.Outcome });
        }
    }

    private static (SearchQueryOutcome Outcome, string Code)? Unavailable(Exception e) => e switch
    {
        WebSearchUnavailableException => (SearchQueryOutcome.ProviderNotAnswering, JobOutcome.ExceptionCode(e)),
        WebSearchProviderFaultException => (SearchQueryOutcome.ProviderFault, WebSearchCodes.ProviderFault),
        PlatformUnavailableException => (SearchQueryOutcome.PlatformNotAnswering, PlatformUnavailableException.Code),
        _ => null,
    };

    private static SearchRun Answered(SearchRun run, SearchQuery query, GroundingAnswer answer) =>
        run.With(query with { SearchSuggestions = answer.SearchSuggestions }) with
        {
            Results = SearchFilter.Joined(run.Results!, run.Queries!.Count + 1, answer.Results),
            AllowedHosts = [.. run.AllowedHosts!.Union(answer.AllowedHosts, StringComparer.Ordinal)],
        };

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

    public static JobOutcome? Outcome(Exception e) => Unavailable(e) is { } unavailable ? new JobOutcome.Retry(unavailable.Code) : null;

    private void Observe(SearchRun run) => observe?.Invoke(SearchProgress.Of(run));
}

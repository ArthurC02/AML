using Aml.Api.Host;
using Aml.Core.Search;
using Aml.Core.SharedKernel.Ids;
using Aml.Services.Cases.CaseJobs;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;

namespace Aml.Api.Cases;

internal static class CaseSearchesEndpoints
{
    public const string SearchNotConfigured = WebSearchCodes.NotConfigured;

    public static void MapCaseSearches(this IEndpointRouteBuilder app)
    {
        var searches = app.MapGroup("/api/cases/{caseId}/searches");

        searches.MapPost("/", SearchWebAsync)
        .WithSummary("Search the web for the Case's subject: queue a SEARCH_WEB job that searches, reads the pages found and re-analyses the Case")
        .WithDescription("202 with Location /api/cases/{caseId}/searches/{searchId} and the run QUEUED with its SEARCH_WEB job (jobId, batchId; GET /api/batches/{batchId}); each call is a new run with its own random searchId. The job builds the queries from the subject's names alone (cleaned of quotes, invisible and control characters; as written, the Traditional form, at most two romanised names; each quoted, with one fixed keyword list; at most Search:MaxQueries; a form holding a search operator, fewer than two letters or over 100 characters is recorded FORM_REFUSED, one holding four or more digits in total TOO_MANY_DIGITS, neither sent), sends each to the configured search provider (Search:Provider, its settings in docs/feature/external-sources.md#grounding-search-source-3; the answer's cited web sources are the results, each of the provider's redirect links resolved to its real URL; with Platform:Url set, each query string and the count alone go to the public-data platform's searchWeb, which asks its own provider, and the run's provider is recorded as platform), reads the first 10 results of each query and keeps those whose canonical URL's host is on Search:AllowedHosts, once per canonical URL, fetches or reuses each kept page as a received page, and waits for the pages at most Search:MaxWaitMinutes (default 60) after the search. It then re-analyses the Case as a new revision (retrieval mode SOURCE_SEARCH) with the pages read whose final URL after redirects is still on the allowlist and not judged NOT_NEGATIVE. The job payload holds the search id only. An unknown Case, or one without an analysis, is 404. A host with no search provider (Search:Provider unset and no Platform:Url) answers 501 SEARCH_NOT_CONFIGURED. With Platform:Url set, a platform that cannot answer a query (unreachable, past Platform:TimeoutSeconds, a 5xx, its provider unavailable, or no provider on the platform: 501) fails the attempt as PLATFORM_UNAVAILABLE, retried under Batch:MaxAttempts; a refusal (its provider refused the query) dead-letters the job at once.")
        .WithName("searchWeb")
        .WithTags(Tags.Sources);
    }

    private static async Task<Results<Accepted<SearchRun>, NotFound, ProblemHttpResult>> SearchWebAsync(string caseId, [FromServices] CaseSearchJob? service, CancellationToken ct)
    {
        if (service is not { Configured: true })
            return Problems.Of(StatusCodes.Status501NotImplemented, SearchNotConfigured, "This host has no web search provider configured, so it searches nothing.",
                "Set Search:Provider with the provider's settings (docs/feature/external-sources.md#grounding-search-source-3), or Platform:Url to search through the public-data platform; until then screen the customer against received pages (POST /api/pages, pageIds).",
                new { problem = SearchNotConfigured });
        if (await service.SubmitAsync(new CaseId(caseId), ct) is not { } run) return TypedResults.NotFound();
        return TypedResults.Accepted($"/api/cases/{caseId}/searches/{run.SearchId}", run);
    }
}

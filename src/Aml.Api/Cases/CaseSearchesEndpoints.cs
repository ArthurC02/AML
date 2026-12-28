using Aml.Api.Host;
using Aml.Core.Search;
using Aml.Core.SharedKernel;
using Aml.Core.SharedKernel.Ids;
using Aml.Hosting.Host;
using Aml.Services.Cases.CaseJobs;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;

namespace Aml.Api.Cases;

internal static class CaseSearchesEndpoints
{
    public const string SearchNotConfigured = WebSearchCodes.NotConfigured;

    public const string SearchNotNeeded = "SEARCH_NOT_NEEDED";

    public static void MapCaseSearches(this IEndpointRouteBuilder app)
    {
        var searches = app.MapGroup("/cases/{caseId}/searches");

        searches.MapPost("/", SearchWebAsync)
        .WithSummary("Search the web for the Case's subject: queue a SEARCH_WEB job that searches, reads the pages found and re-analyses the Case")
        .WithDescription("202 with Location /api/v1/cases/{caseId}/searches/{searchId} and the run QUEUED with its SEARCH_WEB job (jobId, batchId; GET /api/v1/batches/{batchId}); each call is a new run with its own random searchId. The job builds the queries from the subject's names alone (cleaned of quotes, invisible and control characters; as written, the Traditional form, at most two romanised names; each quoted, with one fixed keyword list; at most Search:MaxQueries; a form holding a search operator, fewer than two letters or over 100 characters is recorded FORM_REFUSED, one holding four or more digits in total TOO_MANY_DIGITS, neither sent), sends each to the configured search provider (Search:Provider, its settings in docs/feature/external-sources.md#grounding-search-source-3; the answer's cited web sources are the results, each of the provider's redirect links resolved to its real URL; reads the first 10 results of each query and keeps those whose canonical URL's host is on Search:AllowedHosts, once per canonical URL, and fetches or reuses each kept page; with Platform:Url set, each query string and the count alone go to the public-data platform's searchWeb, which does all of this with its own provider and allowlist and answers the results with their page ids, and the run's provider is recorded as platform), storing the run after each query so a retried attempt repeats none already answered, and waits for the pages at most Search:MaxWaitMinutes (default 60) after the search. It then re-analyses the Case as a new revision (retrieval mode SOURCE_SEARCH) with the pages read whose final URL after redirects is still on the allowlist and not judged NOT_NEGATIVE, and with how many pages it could not read. The job payload holds the search id only. An unknown Case, or one without an analysis, is 404. A Case whose pages are still being read, or that came with news (attached, or by address), every page of it read and every pair concluded, is 409 SEARCH_NOT_NEEDED: nothing is queued, since each search is paid for. A host with no search provider (Search:Provider unset and no Platform:Url) answers 501 SEARCH_NOT_CONFIGURED. With Platform:Url set, a platform that cannot answer a query (unreachable, past Platform:TimeoutSeconds, a 5xx, or no provider on the platform: 501) fails the attempt as PLATFORM_UNAVAILABLE, and its provider unavailable as in one process, both retried under Batch:MaxAttempts; a refusal (its provider refused the query) dead-letters the job at once.")
        .WithName("searchWeb")
        .WithTags(Tags.Sources)
        .ProducesProblems(404, 409, 501);
    }

    private static async Task<Results<Accepted<SearchRun>, NotFound, ProblemHttpResult>> SearchWebAsync(CaseId caseId, [FromServices] CaseSearchJob? service, CancellationToken ct)
    {
        if (service is null)
            return new CodedProblem(StatusCodes.Status501NotImplemented, SearchNotConfigured, "This host has no web search provider configured, so it searches nothing.",
                "Set Search:Provider with the provider's settings (docs/feature/external-sources.md#grounding-search-source-3), or Platform:Url to search through the public-data platform; until then screen the customer against received pages (POST /api/v1/documents, documentIds).")
                .With(new { problem = SearchNotConfigured });
        try
        {
            return await service.SubmitAsync(caseId, ct) is { } run ? TypedResults.Accepted($"{BusinessApi.Root}/cases/{caseId}/searches/{run.SearchId}", run) : TypedResults.NotFound();
        }
        catch (SearchNotNeededException notNeeded)
        {
            return new CodedProblem(StatusCodes.Status409Conflict, SearchNotNeeded, notNeeded.Message, "Ask again once the pages are read; a concluded Case needs no search, and one is taken when an analysis leaves a pair in REVIEW or a page unread.")
                .With(new { problem = SearchNotNeeded });
        }
    }
}

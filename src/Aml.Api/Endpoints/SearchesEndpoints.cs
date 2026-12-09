using Aml.Core.Pages;
using Aml.Services.Ports;
using Aml.Services;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;

namespace Aml.Api.Endpoints;

internal static class SearchesEndpoints
{
    public const string SearchNotConfigured = "SEARCH_NOT_CONFIGURED";

    public static void MapSearches(this IEndpointRouteBuilder app)
    {
        var searches = app.MapGroup("/api/cases/{caseId}/searches");

        searches.MapPost("/", async Task<Results<Accepted<SearchRun>, NotFound, ProblemHttpResult>> (string caseId, [FromServices] SearchService? service, CancellationToken ct) =>
        {
            if (service is not { Configured: true })
                return Problems.Of(StatusCodes.Status501NotImplemented, SearchNotConfigured, "This host has no web search provider configured, so it searches nothing.",
                    "Set Search:Provider (gemini) with Search:Gemini:ApiKey and Search:Gemini:Model, or Platform:Url to search through the public-data platform; until then screen the customer against received pages (POST /api/pages, pageIds).",
                    new { problem = SearchNotConfigured });
            if (await service.SubmitAsync(caseId, ct) is not { } run) return TypedResults.NotFound();
            return TypedResults.Accepted($"/api/cases/{caseId}/searches/{run.SearchId}", run);
        })
        .WithSummary("Search the web for the Case's subject: queue a SEARCH_WEB job that searches, reads the pages found and re-analyses the Case")
        .WithDescription("202 with Location /api/cases/{caseId}/searches/{searchId} and the run QUEUED with its SEARCH_WEB job (jobId, batchId; GET /api/batches/{batchId}); each call is a new run with its own random searchId. The job builds the queries from the subject's names alone (cleaned of quotes, invisible and control characters; as written, the Traditional form, at most two romanised names; each quoted, with one fixed keyword list; at most Search:MaxQueries; a form holding a search operator, fewer than two letters or over 100 characters is recorded FORM_REFUSED, one holding four or more digits in total TOO_MANY_DIGITS, neither sent), sends each to the provider (Search:Provider: gemini, Gemini with Google Search grounding; the answer's cited web sources are the results, each Google redirect link resolved to its real URL; with Platform:Url set, each query string and the count alone go to the public-data platform's searchWeb, which asks its own provider, and the run's provider is recorded as platform), reads the first 10 results of each query and keeps those whose canonical URL's host is on Search:AllowedHosts, once per canonical URL, fetches or reuses each kept page as a received page, and waits for the pages at most Search:MaxWaitMinutes (default 60) after the search. It then re-analyses the Case as a new revision (retrieval mode SOURCE_SEARCH) with the pages read whose final URL after redirects is still on the allowlist and not judged NOT_NEGATIVE. The job payload holds the search id only. An unknown Case, or one without an analysis, is 404. A host with no search provider (Search:Provider unset and no Platform:Url) answers 501 SEARCH_NOT_CONFIGURED. With Platform:Url set, a platform that cannot answer a query (unreachable, past Platform:TimeoutSeconds, a 5xx, its provider unavailable, or no provider on the platform: 501) fails the attempt as PLATFORM_UNAVAILABLE, retried under Batch:MaxAttempts; a refusal (its provider refused the query) dead-letters the job at once.")
        .WithName("searchWeb")
        .WithTags(Tags.Sources);

        searches.MapGet("/{searchId}", async Task<Results<Ok<SearchRun>, NotFound>> (string caseId, string searchId, ISearchStore store, CancellationToken ct) =>
            await store.GetAsync(searchId, ct) is { } run && run.CaseId == caseId ? TypedResults.Ok(run) : TypedResults.NotFound())
        .WithSummary("One search run: its queries, each result with its allowlist outcome, page status, page judgment tier and use")
        .WithDescription("status QUEUED (the job not yet run), WAITING (searched, the pages found being read), COMPLETED (with revision when this run itself wrote one) or FAILED (its SEARCH_WEB job dead-lettered; problem is the job's JOB_ERROR code; a rerun of the batch puts it back to WAITING or QUEUED). queries[] holds each query's text (the subject's name form: personal data, kept with the Case and never logged) and outcome: SENT; FORM_REFUSED (a search operator, fewer than two letters, or over 100 characters); TOO_MANY_DIGITS (four or more digits in total); neither of the last two is sent; and for a sent query the provider's searchSuggestions, the HTML block it requires to be shown with the results (null when it gave none). results[] holds each result's query number, rank, URL (the real URL after the provider's redirect link, at most 2,048 characters; null when none was given or resolved) and title (at most 300; never evidence), outcome (KEPT, NOT_ALLOWED, DUPLICATE_URL, URL_REFUSED with the rule, LINK_UNRESOLVED with the page problem that stopped the redirect link's resolution), and for a KEPT result its pageId (GET /api/pages/{pageId} while the run waits; once the run has completed the page is released and the id names no stored page unless a received URL keeps it: the copy is the snapshot pinned with the Case, and naming the id in pageIds is PAGE_UNUSABLE), page status, judgment status and tier when judged, and use once settled: PINNED; JUDGED_NOT_NEGATIVE; PAGE_NOT_READ (REFUSED or FAILED); PAGE_OFF_ALLOWLIST (its final URL after redirects is on a host not allowed); PAGE_NOT_SETTLED (still PENDING when the wait, Search:MaxWaitMinutes, ended). The snippet is not kept. A searchId unknown or of another Case is 404.")
        .WithExample("search-run.json", "200")
        .WithName("getSearch")
        .WithTags(Tags.Sources);
    }
}

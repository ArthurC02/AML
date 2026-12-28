using Aml.Api.Host;
using Aml.Core.Search;
using Aml.Core.SharedKernel.Ids;
using Aml.Hosting.Host;
using Aml.Services.Ports;
using Microsoft.AspNetCore.Http.HttpResults;

namespace Aml.Api.Search;

internal static class SearchesEndpoints
{
    public static void MapSearches(this IEndpointRouteBuilder app)
    {
        var searches = app.MapGroup("/cases/{caseId}/searches");

        searches.MapGet("/{searchId}", GetSearchAsync)
        .WithSummary("One search run: its queries, each result with its allowlist outcome, page status, page judgment tier and use")
        .WithDescription("status QUEUED (the job not yet run), WAITING (searched, the pages found being read), COMPLETED (with revision when this run itself wrote one) or FAILED (its SEARCH_WEB job dead-lettered; problem is the job's JOB_ERROR code; a rerun of the batch puts it back to WAITING or QUEUED). queries[] holds each query's text (the subject's name form: personal data, kept with the Case and never logged) and outcome: SENT; FORM_REFUSED (a search operator, fewer than two letters, or over 100 characters); TOO_MANY_DIGITS (four or more digits in total); neither of the last two is sent; and for a sent query the provider's searchSuggestions, the HTML block it requires to be shown with the results (absent when it gave none). results[] holds each result's query number, rank, URL (the real URL after the provider's redirect link, at most 2,048 characters; absent when none was given or resolved) and title (at most 300; never evidence), outcome (ALLOWED, NOT_ALLOWED, DUPLICATE_URL, URL_REFUSED with the rule, LINK_UNRESOLVED with the page problem that stopped the redirect link's resolution, NOT_SUBMITTED for a page to keep that could not be submitted for reading after the provider had answered, so it is not read and has no documentId), and for a ALLOWED result its documentId (GET /api/v1/documents/{documentId} for a bounded time only, unless a received URL names the page too: the copy that stays is the snapshot pinned with the Case, and naming the id of a page removed since in documentIds is DOCUMENT_UNUSABLE), page status, judgment status and tier when judged, and use once settled: PINNED; JUDGED_NOT_NEGATIVE; DOCUMENT_NOT_READ (REFUSED or FAILED, or removed before the run read it, then without a page status); PAGE_OFF_ALLOWLIST (its final URL after redirects is on a host not allowed); DOCUMENT_NOT_SETTLED (still PENDING when the wait, Search:MaxWaitMinutes, ended). documentsNotRead, once settled, counts the pages the run should have read and did not (DOCUMENT_NOT_READ, DOCUMENT_NOT_SETTLED, NOT_SUBMITTED, each page once): above 0 the search is not complete, and the Case's conclusion, explanation and report say so. allowedHosts is the allowlist the results were judged by. The snippet is not kept. A searchId unknown or of another Case is 404.")
        .WithExample("search-run.json", "200")
        .WithName("getSearch")
        .WithTags(Tags.Sources)
        .ProducesProblems(404);
    }

    private static async Task<Results<Ok<SearchRun>, NotFound>> GetSearchAsync(CaseId caseId, SearchId searchId, ISearchStore store, CancellationToken ct) =>
        await store.GetAsync(searchId, ct) is { } run && run.CaseId == caseId ? TypedResults.Ok(run) : TypedResults.NotFound();
}

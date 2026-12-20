using Aml.Api.Host;
using Aml.Core.Search;
using Aml.Core.SharedKernel.Ids;
using Aml.Services.Ports;
using Microsoft.AspNetCore.Http.HttpResults;

namespace Aml.Api.Search;

internal static class SearchesEndpoints
{
    public static void MapSearches(this IEndpointRouteBuilder app)
    {
        var searches = app.MapGroup("/api/cases/{caseId}/searches");

        searches.MapGet("/{searchId}", GetSearchAsync)
        .WithSummary("One search run: its queries, each result with its allowlist outcome, page status, page judgment tier and use")
        .WithDescription("status QUEUED (the job not yet run), WAITING (searched, the pages found being read), COMPLETED (with revision when this run itself wrote one) or FAILED (its SEARCH_WEB job dead-lettered; problem is the job's JOB_ERROR code; a rerun of the batch puts it back to WAITING or QUEUED). queries[] holds each query's text (the subject's name form: personal data, kept with the Case and never logged) and outcome: SENT; FORM_REFUSED (a search operator, fewer than two letters, or over 100 characters); TOO_MANY_DIGITS (four or more digits in total); neither of the last two is sent; and for a sent query the provider's searchSuggestions, the HTML block it requires to be shown with the results (null when it gave none). results[] holds each result's query number, rank, URL (the real URL after the provider's redirect link, at most 2,048 characters; null when none was given or resolved) and title (at most 300; never evidence), outcome (KEPT, NOT_ALLOWED, DUPLICATE_URL, URL_REFUSED with the rule, LINK_UNRESOLVED with the page problem that stopped the redirect link's resolution), and for a KEPT result its pageId (GET /api/pages/{pageId} while the run waits; once the run has completed the page is released and the id names no stored page unless a received URL keeps it: the copy is the snapshot pinned with the Case, and naming the id in pageIds is PAGE_UNUSABLE), page status, judgment status and tier when judged, and use once settled: PINNED; JUDGED_NOT_NEGATIVE; PAGE_NOT_READ (REFUSED or FAILED); PAGE_OFF_ALLOWLIST (its final URL after redirects is on a host not allowed); PAGE_NOT_SETTLED (still PENDING when the wait, Search:MaxWaitMinutes, ended). The snippet is not kept. A searchId unknown or of another Case is 404.")
        .WithExample("search-run.json", "200")
        .WithName("getSearch")
        .WithTags(Tags.Sources);
    }

    private static async Task<Results<Ok<SearchRun>, NotFound>> GetSearchAsync(string caseId, string searchId, ISearchStore store, CancellationToken ct) =>
        await store.GetAsync(new SearchId(searchId), ct) is { } run && run.CaseId == new CaseId(caseId) ? TypedResults.Ok(run) : TypedResults.NotFound();
}

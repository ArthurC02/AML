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
        .WithSummary(SearchesEndpointWords.GetSummary)
        .WithDescription(SearchesEndpointWords.GetDescription)
        .WithExample("search-run.json", "200")
        .WithName("getSearch")
        .WithTags(Tags.Sources)
        .ProducesProblems(404);
    }

    private static async Task<Results<Ok<SearchRun>, NotFound>> GetSearchAsync(CaseId caseId, SearchId searchId, ISearchStore store, CancellationToken ct) =>
        await store.GetAsync(searchId, ct) is { } run && run.CaseId == caseId ? TypedResults.Ok(run) : TypedResults.NotFound();
}

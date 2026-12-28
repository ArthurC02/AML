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
        .WithSummary(CaseSearchesEndpointWords.SearchSummary)
        .WithDescription(CaseSearchesEndpointWords.SearchDescription)
        .WithName("searchWeb")
        .WithTags(Tags.Sources)
        .ProducesProblems(404, 409, 501);
    }

    private static async Task<Results<Accepted<SearchRun>, NotFound, ProblemHttpResult>> SearchWebAsync(CaseId caseId, [FromServices] CaseSearchJob? service, CancellationToken ct)
    {
        if (service is null)
            return new CodedProblem(StatusCodes.Status501NotImplemented, SearchNotConfigured, CaseSearchesEndpointWords.NotConfigured, CaseSearchesEndpointWords.NotConfiguredFix)
                .With(new { problem = SearchNotConfigured });
        try
        {
            return await service.SubmitAsync(caseId, ct) is { } run ? TypedResults.Accepted($"{BusinessApi.Root}/cases/{caseId}/searches/{run.SearchId}", run) : TypedResults.NotFound();
        }
        catch (SearchNotNeededException notNeeded)
        {
            return new CodedProblem(StatusCodes.Status409Conflict, SearchNotNeeded, notNeeded.Message, CaseSearchesEndpointWords.NotNeededFix)
                .With(new { problem = SearchNotNeeded });
        }
    }
}

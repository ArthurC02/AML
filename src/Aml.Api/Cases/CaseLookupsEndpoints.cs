using Aml.Api.Host;
using Aml.Core.Cases.JudgmentLookups;
using Aml.Core.SharedKernel;
using Aml.Core.SharedKernel.Ids;
using Aml.Hosting.Host;
using Aml.Services.Cases.CaseJobs;
using Aml.Services.Ports;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;

namespace Aml.Api.Cases;

internal static class CaseLookupsEndpoints
{
    public const string LookupNotConfigured = "LOOKUP_NOT_CONFIGURED";

    public static void MapCaseLookups(this IEndpointRouteBuilder app)
    {
        var lookups = app.MapGroup("/cases/{caseId}/lookups");

        lookups.MapPost("/", LookUpJudgmentsAsync)
        .WithSummary(CaseLookupsEndpointWords.LookUpSummary)
        .WithDescription(CaseLookupsEndpointWords.LookUpDescription)
        .WithName("lookUpJudgments")
        .WithTags(Tags.Sources)
        .ProducesProblems(404, 501);

        lookups.MapGet("/{lookupId}", GetLookupAsync)
        .WithSummary(CaseLookupsEndpointWords.GetSummary)
        .WithDescription(CaseLookupsEndpointWords.GetDescription)
        .WithExample("judgment-lookup-run.json", "200")
        .WithName("getLookup")
        .WithTags(Tags.Sources)
        .ProducesProblems(404);
    }

    private static async Task<Results<Accepted<JudgmentLookupRun>, NotFound, ProblemHttpResult>> LookUpJudgmentsAsync(CaseId caseId, [FromServices] CaseLookupJob? service, CancellationToken ct)
    {
        if (service is null)
            return new CodedProblem(StatusCodes.Status501NotImplemented, LookupNotConfigured, CaseLookupsEndpointWords.NotConfigured, CaseLookupsEndpointWords.NotConfiguredFix)
                .With(new { problem = LookupNotConfigured });
        if (await service.SubmitAsync(caseId, ct) is not { } run) return TypedResults.NotFound();
        return TypedResults.Accepted($"{BusinessApi.Root}/cases/{caseId}/lookups/{run.LookupId}", run);
    }

    private static async Task<Results<Ok<JudgmentLookupRun>, NotFound>> GetLookupAsync(CaseId caseId, LookupId lookupId, IJudgmentLookupStore store, CancellationToken ct) =>
        await store.GetAsync(lookupId, ct) is { } run && run.CaseId == caseId ? TypedResults.Ok(run) : TypedResults.NotFound();
}

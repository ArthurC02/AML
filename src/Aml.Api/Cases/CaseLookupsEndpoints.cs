using Aml.Api.Host;
using Aml.Core.Cases.JudgmentLookups;
using Aml.Core.SharedKernel.Ids;
using Aml.Hosting.Host;
using Aml.Services.Ports;
using Microsoft.AspNetCore.Http.HttpResults;

namespace Aml.Api.Cases;

internal static class CaseLookupsEndpoints
{
    public static void MapCaseLookups(this IEndpointRouteBuilder app) =>
        app.MapGet("/cases/{caseId}/lookups/{lookupId}", GetLookupAsync)
        .WithSummary(CaseLookupsEndpointWords.GetSummary)
        .WithDescription(CaseLookupsEndpointWords.GetDescription)
        .WithExample("judgment-lookup-run.json", "200")
        .WithName("getLookup")
        .WithTags(Tags.Sources)
        .ProducesProblems(404);

    private static async Task<Results<Ok<JudgmentLookupRun>, NotFound>> GetLookupAsync(CaseId caseId, LookupId lookupId, IJudgmentLookupStore store, CancellationToken ct) =>
        await store.GetAsync(lookupId, ct) is { } run && run.CaseId == caseId ? TypedResults.Ok(run) : TypedResults.NotFound();
}

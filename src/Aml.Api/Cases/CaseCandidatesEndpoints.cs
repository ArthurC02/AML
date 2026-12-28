using Aml.Api.Host;
using Aml.Api.PartiesAndLists;
using Aml.Core.PartiesAndLists.Retrieval;
using Aml.Core.SharedKernel.Ids;
using Aml.Hosting.Host;
using Aml.Services.Cases;
using Microsoft.AspNetCore.Http.HttpResults;

namespace Aml.Api.Cases;

internal static class CaseCandidatesEndpoints
{
    public static void MapCaseCandidates(this RouteGroupBuilder cases) =>
        cases.MapGet("/{caseId}/candidates", ListCaseCandidatesAsync)
        .WithSummary("A Case's candidate Profiles: source=table (CONTROLLED_SET, its own candidate table, the default) or source=search (INDEX_SEARCH, the list search kept with its latest input; empty when it asked for none)")
        .WithDescription("The Profiles a Case was screened against. truncated marks a list cut by top, or an ORG_STEM route cut at 100.")
        .WithName("listCaseCandidates")
        .WithTags(Tags.Cases)
        .ProducesProblems(400, 404);

    [System.Diagnostics.CodeAnalysis.SuppressMessage("Design", "AML0023", Justification = "Route handler: its parameters are bound from the request")]
    private static async Task<Results<Ok<IReadOnlyList<RetrievedProfile>>, NotFound, ProblemHttpResult>> ListCaseCandidatesAsync(
        CaseId caseId, string? source, int? top, CaseCandidates candidates, CancellationToken ct)
    {
        if (source is not (null or "table" or "search"))
            return ProblemResponses.Invalid($"Unknown source '{source}'.", "Send source=table (the Case's candidate table) or source=search (the list search kept with its latest input).", new { parameter = "source" });
        if (ListProblems.Top(top) is { } invalid) return invalid;
        var from = source == "search" ? CandidateSource.ListSearch : CandidateSource.CaseTable;
        var found = await candidates.GetAsync(caseId, from, top ?? ProfilesEndpoints.DefaultTop, ct);
        return found is null ? TypedResults.NotFound() : TypedResults.Ok(found);
    }
}

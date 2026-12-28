using System.Globalization;
using Aml.Api.Host;
using Aml.Core.Cases.State;
using Aml.Core.SharedKernel.Ids;
using Aml.Hosting.Host;
using Aml.Services.Cases;
using Aml.Services.Cases.Intake;
using Microsoft.AspNetCore.Http.HttpResults;
using static Aml.Api.Cases.CasesEndpoints;

namespace Aml.Api.Cases;

internal static class CaseProgressEndpoints
{
    public static void MapCaseProgress(this RouteGroupBuilder cases)
    {
        cases.MapGet("/changes", ListChangesAsync)
        .Produces<CaseChanges>()
        .WithSummary(CaseProgressEndpointWords.ChangesSummary)
        .WithDescription(CaseProgressEndpointWords.ChangesDescription)
        .WithName("listCaseChanges")
        .WithTags(Tags.Cases)
        .ProducesProblems(400);

        cases.MapPost("/{caseId}/resume", ResumeCaseAsync)
        .Produces<CaseSummary>(StatusCodes.Status202Accepted)
        .Produces<CaseSummary>()
        .WithSummary(CaseProgressEndpointWords.ResumeSummary)
        .WithDescription(CaseProgressEndpointWords.ResumeDescription)
        .WithExample(Examples.CaseSummary, "200")
        .WithName("resumeCase")
        .WithTags(Tags.Cases)
        .ProducesProblems(404);
    }

    private static async Task<Results<JsonHttpResult<CaseChanges>, ProblemHttpResult>> ListChangesAsync(string? after, int? pageSize, StoredCases stored, CancellationToken ct)
    {
        if (Problems.Paging(pageSize, null, out var page) is { } paging) return paging;
        var read = 0L;
        if (!string.IsNullOrEmpty(after) && !long.TryParse(after, NumberStyles.None, CultureInfo.InvariantCulture, out read))
            return ProblemResponses.Invalid("after was not issued by this API.", "Send the cursor of the last answer unchanged, or leave it out to read from the first Case that finished.", new { parameter = "after" });
        return View(await stored.GetChangesAsync(read, page.Size, ct));
    }

    private static async Task<Results<JsonHttpResult<CaseSummary>, NotFound>> ResumeCaseAsync(CaseId caseId, HttpRequest request, CaseIntake intake, CancellationToken ct)
    {
        if (await intake.ResumeAsync(caseId, ct) is not var (summary, queued)) return TypedResults.NotFound();
        return queued ? Accepted(request, summary) : View(summary);
    }
}

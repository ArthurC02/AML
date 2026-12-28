using Aml.Api.Host;
using Aml.Core.Cases;
using Aml.Core.SharedKernel;
using Aml.Core.SharedKernel.Ids;
using Aml.Hosting.Host;
using Aml.Services.Cases.CaseJobs;
using Aml.Services.Cases.Intake;
using Aml.Services.Jobs;
using Aml.Services.Ports;
using Microsoft.AspNetCore.Http.HttpResults;

namespace Aml.Api.Cases;

internal static class BatchesEndpoints
{
    public static void MapBatches(this IEndpointRouteBuilder app)
    {
        var batches = app.MapGroup("/batches");

        batches.MapPost("/", SubmitBatchAsync)
        .WithSummary(BatchesEndpointWords.SubmitSummary)
        .WithDescription(BatchesEndpointWords.SubmitDescription)
        .WithName("submitBatch")
        .WithTags(Tags.Batches)
        .ProducesProblems(400, 408, 409, 413, 415, 503);

        batches.MapGet("/{batchId}", GetBatchStatusAsync)
        .WithSummary(BatchesEndpointWords.GetStatusSummary)
        .WithDescription(BatchesEndpointWords.GetStatusDescription)
        .WithName("getBatchStatus")
        .WithTags(Tags.Batches)
        .ProducesProblems(400, 404);

        batches.MapPost("/{batchId}/rerun", RerunBatchAsync)
        .WithSummary(BatchesEndpointWords.RerunSummary)
        .WithDescription(BatchesEndpointWords.RerunDescription)
        .WithName("rerunBatch")
        .WithTags(Tags.Batches)
        .ProducesProblems(404);
    }

    private static async Task<Results<Accepted<BatchSubmitted>, ProblemHttpResult>> SubmitBatchAsync(BatchItemRequest[] items, CaseIntake intake, CancellationToken ct)
    {
        if (ItemsProblem(items) is { } itemsProblem) return itemsProblem;
        var urls = items.Select(i => PageUrls.Read(i.PageUrls)).ToList();
        if (urls.SelectMany((u, index) => CaseProblems.PageUrlErrors(u, index)).ToList() is { Count: > 0 } urlErrors) return CaseProblems.PageUrlsRefused(urlErrors);
        var (submitted, refused) = await intake.SubmitAsync(items, urls, ct);
        return submitted is null ? CaseProblems.Documents(refused!) : TypedResults.Accepted($"{BusinessApi.Root}/batches/{submitted.BatchId}", submitted);
    }

    [System.Diagnostics.CodeAnalysis.SuppressMessage("Design", "AML0023", Justification = "Route handler: its parameters are bound from the request")]
    private static async Task<Results<Ok<BatchStatus>, NotFound, ProblemHttpResult>> GetBatchStatusAsync(
        BatchId batchId, string? view, string? status, int? pageSize, string? pageToken, BatchService service, CancellationToken ct)
    {
        if (view is not (null or "summary" or "full"))
            return ProblemResponses.Invalid($"Unknown view '{view}'.", "Send view=summary (items not yet succeeded) or view=full (every item).", new { parameter = "view" });
        if (StatusFilter(status, out var only) is { } statusProblem) return statusProblem;
        if (Problems.Paging(pageSize, pageToken, out var page) is { } paging) return paging;
        var ofView = view == "full" ? BatchService.Every : BatchService.NotYetSucceeded;
        var batch = await service.GetAsync(batchId, only is { } asked ? [asked] : ofView, page, ct);
        return batch is null ? TypedResults.NotFound() : TypedResults.Ok(batch);
    }

    private static async Task<Results<Ok<RerunResponse>, NotFound>> RerunBatchAsync(BatchId batchId, IJobStore jobs, TimeProvider clock, CancellationToken ct) =>
        (await jobs.CountsAsync(batchId, ct)).Count == 0 ? TypedResults.NotFound() : TypedResults.Ok(new RerunResponse(await jobs.RerunAsync(batchId, clock.GetUtcNow(), ct)));

    private static ProblemHttpResult? ItemsProblem(BatchItemRequest[] items)
    {
        var fix = $"Give every item subjectRef, triggerEventId and files: file name → text of a .txt, .html or .htm file up to {Uploads.MaxSizeText}.";
        if (items.Length == 0) return ProblemResponses.Invalid("No items", fix, new { parameter = "body" });
        var invalid = items.SelectMany((item, index) => CaseUploads.MissingParts(item).Concat(CaseUploads.ItemFileErrors(item)).Select(error => new { item = index, error })).ToArray();
        return invalid.Length > 0
            ? ProblemResponses.Invalid($"Every item needs subjectRef and triggerEventId (up to {CaseUploads.MaxRefLength} characters) and readable files", fix, invalid)
            : null;
    }

    private static ProblemHttpResult? StatusFilter(string? status, out JobStatus? only)
    {
        only = null;
        if (status is null) return null;
        if (!EnumCodes.TryParseCode<JobStatus>(status, out var parsed))
            return ProblemResponses.Invalid($"Unknown status '{status}'.", "Send status=PENDING, RUNNING, SUCCEEDED or DEAD_LETTER.", new { parameter = "status" });
        only = parsed;
        return null;
    }
}

internal sealed record RerunResponse(int Requeued);

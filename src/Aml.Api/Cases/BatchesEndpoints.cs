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
        .WithSummary("Queue many Cases for analysis")
        .WithDescription("Each item has subjectRef, triggerEventId and files (file name → text content) and optional pageIds, pageUrls and searchList, the same inputs as POST /api/v1/cases; the list search runs at submission, every item's pageUrls are submitted at submission in one call (a URL that breaks a rule, or more than 500 for one item, refuses the whole batch with 400 INVALID_REQUEST, errors[] naming the item, the URL's index and the rule), each page already READ pinned into the item and those still being read pinned later by the Case's PIN_CASE_PAGES job, and each named page is taken as stored at submission (PAGE_NOT_READY 409 while one is PENDING, PAGE_UNUSABLE 400 for an unknown, REFUSED or FAILED one, and with Platform:Url set 503 PLATFORM_UNAVAILABLE when the public-data platform cannot answer for them, each for the whole batch). A searchList item carrying a 名單資料_<id> or 新聞資訊_<id> file whose id is no row of its candidate table refuses the whole batch with 400 INPUT_UNREADABLE (NOT_IN_CASE_TABLE); a list still being imported answers 503 LIST_CHANGING with Retry-After. Items already queued under the same triggerEventId and subjectRef are not queued again; duplicates names, for each, the job that holds its key: idempotencyKey, batchId (the batch to read at GET /api/v1/batches/{batchId}), jobId and status. An item whose earlier job is DEAD_LETTER is queued again as a new job, with the files sent now; when the Case already has a revision the job names it and does not analyse them (POST /api/v1/cases/{caseId}/analyses does). Returns 202 with batchId; progress is at GET /api/v1/batches/{batchId}.")
        .WithName("submitBatch")
        .WithTags(Tags.Batches)
        .ProducesProblems(400, 408, 409, 413, 415, 503);

        batches.MapGet("/{batchId}", GetBatchStatusAsync)
        .WithSummary("Batch progress: counts per status and one page of items with their Case, revision, attempts and error code")
        .WithDescription("The progress of a submitted batch. view=summary (default) lists the items not yet succeeded; view=full lists every item; status= lists one status. Items come oldest first, pageSize (default 20, at most 100) at a time, with nextPageToken when more follow.")
        .WithName("getBatchStatus")
        .WithTags(Tags.Batches)
        .ProducesProblems(400, 404);

        batches.MapPost("/{batchId}/rerun", RerunBatchAsync)
        .WithSummary("Operator re-run: dead-lettered items of the batch go back to the queue with a fresh retry budget")
        .WithDescription("For transient failures (TIMEOUT, LEASE_EXPIRED, RELEASE_LIMIT, EXCEPTION:<type>) after their cause is fixed. Every dead-lettered item is requeued, except one submitted again since (it has no idempotencyKey); INVALID_INPUT and INVALID_PAYLOAD fail the same way again, so fixed files for INVALID_INPUT are submitted again with POST /api/v1/batches. Returns how many items were requeued.")
        .WithName("rerunBatch")
        .WithTags(Tags.Batches)
        .ProducesProblems(404);
    }

    // A platform that cannot answer for the named pages (Platform:Url) is 503 PLATFORM_UNAVAILABLE for the whole batch, nothing queued.
    private static async Task<Results<Accepted<BatchSubmitted>, ProblemHttpResult>> SubmitBatchAsync(BatchItemRequest[] items, CaseIntake intake, CancellationToken ct)
    {
        if (ItemsProblem(items) is { } itemsProblem) return itemsProblem;
        var urls = items.Select(i => PageUrls.Read(i.PageUrls)).ToList();
        if (urls.SelectMany((u, index) => CaseProblems.PageUrlErrors(u, index)).ToList() is { Count: > 0 } urlErrors) return CaseProblems.PageUrlsRefused(urlErrors);
        return (await intake.SubmitAsync(items, urls, ct)).Match<Results<Accepted<BatchSubmitted>, ProblemHttpResult>>(
            submitted => TypedResults.Accepted($"{BusinessApi.Root}/batches/{submitted.BatchId}", submitted), refused => CaseProblems.Pages(refused));
    }

    private static async Task<Results<Ok<BatchStatus>, NotFound, ProblemHttpResult>> GetBatchStatusAsync(
        BatchId batchId, string? view, string? status, int? pageSize, string? pageToken, BatchService service, CancellationToken ct)
    {
        if (view is not (null or "summary" or "full"))
            return Problems.Of(Problems.InvalidRequest, $"Unknown view '{view}'.", "Send view=summary (items not yet succeeded) or view=full (every item).", new { parameter = "view" });
        if (StatusFilter(status, out var only) is { } statusProblem) return statusProblem;
        if (Problems.Paging(pageSize, pageToken, out var size, out var after) is { } paging) return paging;
        var batch = await service.GetAsync(batchId, ct, view == "full" ? BatchView.Every : BatchView.NotYetSucceeded, only, size, after);
        return batch is null ? TypedResults.NotFound() : TypedResults.Ok(batch);
    }

    private static async Task<Results<Ok<RerunResponse>, NotFound>> RerunBatchAsync(BatchId batchId, BatchService service, CancellationToken ct) =>
        await service.GetAsync(batchId, ct, pageSize: 1) is null ? TypedResults.NotFound() : TypedResults.Ok(new RerunResponse(await service.RerunAsync(batchId, ct)));

    // The rules of POST /api/v1/cases, so an item accepted here does not dead-letter later on its names.
    private static ProblemHttpResult? ItemsProblem(BatchItemRequest[] items)
    {
        var fix = $"Give every item subjectRef, triggerEventId and files: file name → text of a .txt, .html or .htm file up to {Uploads.MaxSizeText}.";
        if (items.Length == 0) return Problems.Of(Problems.InvalidRequest, "No items", fix, new { parameter = "body" });
        var invalid = items.SelectMany((item, index) => CaseUploads.ItemErrors(item).Select(error => new { item = index, error })).ToArray();
        return invalid.Length > 0
            ? Problems.Of(Problems.InvalidRequest, $"Every item needs subjectRef and triggerEventId (up to {CaseUploads.MaxRefLength} characters) and readable files", fix, invalid)
            : null;
    }

    private static ProblemHttpResult? StatusFilter(string? status, out JobStatus? only)
    {
        only = null;
        if (status is null) return null;
        if (!EnumCodes.TryParseCode<JobStatus>(status, out var parsed))
            return Problems.Of(Problems.InvalidRequest, $"Unknown status '{status}'.", "Send status=PENDING, RUNNING, SUCCEEDED or DEAD_LETTER.", new { parameter = "status" });
        only = parsed;
        return null;
    }
}

internal sealed record RerunResponse(int Requeued);

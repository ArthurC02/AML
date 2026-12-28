namespace Aml.Api.Cases;

internal static class BatchesEndpointWords
{
    public const string SubmitSummary = "Queue many Cases for analysis";

    public const string SubmitDescription =
        "Each item has subjectRef, triggerEventId and files (file name → text content) and optional documentIds, pageUrls and searchList, the same inputs as POST /api/v1/cases; "
        + "the list search runs at submission, every item's pageUrls and the source URLs of its adverse-news Profiles are submitted at submission in one call (of the pageUrls,a URL that breaks "
        + "a rule, or more than 500 for one item, refuses the whole batch with 400 INVALID_REQUEST, errors[] naming the item, the URL's index and the rule), each page already READ pinned into "
        + "the item and those still being read pinned later by the Case's PIN_CASE_DOCUMENTS job, and each named page is taken as stored at submission (DOCUMENT_NOT_READY 409 while one is "
        + "PENDING, DOCUMENT_UNUSABLE 400 for an unknown, REFUSED or FAILED one, each for the whole batch). "
        + "With Platform:Url set, a public-data platform that cannot be used does not stop the batch: the pages are counted as still being read and the attached news is marked as not read yet, "
        + "and each Case's PIN_CASE_DOCUMENTS job reads them later, as for POST /api/v1/cases. "
        + "A searchList item carrying a 名單資料_<id> or 新聞資訊_<id> file whose id is no row of its candidate table refuses the whole batch with 400 INPUT_UNREADABLE (NOT_IN_CASE_TABLE); "
        + "a list still being imported answers 503 LIST_CHANGING with Retry-After. "
        + "Items already queued under the same triggerEventId and subjectRef are not queued again; duplicates names, for each, the job that holds its key: idempotencyKey, "
        + "batchId (the batch to read at GET /api/v1/batches/{batchId}), jobId and status. "
        + "An item whose earlier job is DEAD_LETTER is queued again as a new job, with the files sent now; when the Case already has a revision the job names it and does not analyse them "
        + "(POST /api/v1/cases/{caseId}/analyses does). Returns 202 with batchId; progress is at GET /api/v1/batches/{batchId}.";

    public const string GetStatusSummary = "Batch progress: counts per status and one page of items with their Case, revision, attempts and error code";

    public const string GetStatusDescription =
        "The progress of a submitted batch. view=summary (default) lists the items not yet succeeded; view=full lists every item; status= lists one status. "
        + "Items come oldest first, pageSize (default 20, at most 100) at a time, with nextPageToken when more follow.";

    public const string RerunSummary = "Operator re-run: dead-lettered items of the batch go back to the queue with a fresh retry budget";

    public const string RerunDescription =
        "For transient failures (TIMEOUT, LEASE_EXPIRED, RELEASE_LIMIT, EXCEPTION:<type>) after their cause is fixed. "
        + "Every dead-lettered item is requeued, except one submitted again since (it has no idempotencyKey); INVALID_INPUT and INVALID_PAYLOAD fail the same way again, "
        + "so fixed files for INVALID_INPUT are submitted again with POST /api/v1/batches. Returns how many items were requeued.";
}

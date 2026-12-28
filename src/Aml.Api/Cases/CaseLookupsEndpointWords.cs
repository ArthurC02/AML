namespace Aml.Api.Cases;

internal static class CaseLookupsEndpointWords
{
    public const string LookUpSummary =
        "Look up the court judgments naming the Case's subject: queue a LOOK_UP_JUDGMENTS job that asks the platform, pins the judgments found and re-analyses the Case";

    public const string LookUpDescription =
        "202 with Location /api/v1/cases/{caseId}/lookups/{lookupId} and the run QUEUED with its LOOK_UP_JUDGMENTS job (jobId, batchId; GET /api/v1/batches/{batchId}); "
        + "each call is a new run with its own random lookupId. "
        + "The job sends the public-data platform's lookupPersons the subject's own name forms, as screened, and the birth year when the full date of birth is known, nothing else, and reads its "
        + "answers until none follows or JudgmentLookup:MaxJudgments (default 100) judgments the Case does not hold are found, past which the lookup is incomplete (MORE_PAGES); "
        + "a further lookup takes the next ones, until none is left. "
        + "Each judgment found is pinned with its text as Case input and its persons compared as a found web page's are (retrieval mode SOURCE_JUDGMENT, keys JY:<judgmentId>-<n>); "
        + "no decision rule differs. "
        + "A judgment the Case already holds is asked for by its document id at every lookup and leaves the new revision only when the platform has no such document (withdrawn by the court), "
        + "never because the lookup did not list it. "
        + "A new revision is written when a judgment, leftOut, incomplete, or the coverage's from, notRead, kinds or courts differ from what the Case holds, or through is earlier; "
        + "a later through or indexReadAt alone writes none, and the Case summary's judgmentLookup shows this run all the same. "
        + "A legal person is not looked up: no name is sent, the run is NOT_SUPPORTED and the Case says so. An unknown Case, or one without an analysis, is 404. "
        + "A host without Platform:Url answers 501 LOOKUP_NOT_CONFIGURED. "
        + "A platform that cannot answer (unreachable, past Platform:TimeoutSeconds, a 5xx, its index not ready) defers the job as PLATFORM_UNAVAILABLE without spending an attempt, until CaseWorkflow:MaxWaitHours (default 4) after the request; a Case's first lookup then completes as incomplete, PLATFORM_NOT_ANSWERING; "
        + "a refusal dead-letters the job at once.";

    public const string GetSummary = "One judgment lookup: whether it was complete, what it could not check, and the judgments pinned";

    public const string GetDescription =
        "status QUEUED (the job not yet run), COMPLETED, NOT_SUPPORTED (a legal person: nothing was sent, which is no answer that nothing exists) or FAILED (its LOOK_UP_JUDGMENTS job "
        + "dead-lettered; problem is the job's JOB_ERROR code; a rerun of the batch puts it back to QUEUED). "
        + "revision is the one this run wrote, absent when it came to what the Case already held. "
        + "result holds complete, true exactly when incomplete is empty; incomplete, why a judgment naming the subject may exist all the same: what was not asked for "
        + "(JUDGMENT_LOOKUP_GAP: SUBJECT_KIND_NOT_SUPPORTED, NAME_NOT_SENT, PLATFORM_NOT_ANSWERING), then what the platform could not check, by the codes it answers (LOOKUP_INCOMPLETE in GET /api/v1/codes, "
        + "MORE_PAGES when JudgmentLookup:MaxJudgments was reached, and a further lookup takes the next ones; DOCUMENT_NOT_READ also when a judgment found could not be read now); "
        + "coverage, when the index of names was read and the days whose judgments had been collected; "
        + "leftOut, how many persons of the name were not compared because every value stated of them is three or more years from the birth year, at most "
        + "(a judgment read again during the lookup can count twice); and judgments[], each with its judgmentId, documentId and whether it was pinned. "
        + "The names and the birth year sent are not kept. A lookupId unknown or of another Case is 404.";

    public const string NotConfigured = "This host has no public-data platform configured, so it looks up no judgments.";

    public const string NotConfiguredFix =
        "Set Platform:Url to look up judgments through the public-data platform; this is not an answer that no judgment names the customer.";
}

namespace Aml.Api.Cases;

internal static class CaseLookupsEndpointWords
{
    public const string GetSummary = "One judgment lookup: whether it was complete, what it could not check, and the judgments pinned";

    public const string GetDescription =
        "A lookup is the LOOK_UP_JUDGMENTS step of the Case's workflow; the Case summary's judgmentLookup names the latest. "
        + "It sends the public-data platform's lookupPersons the subject's own name forms, as screened, and the birth year when the full date of birth is known, nothing else. "
        + "status QUEUED (the job not yet run), COMPLETED, NOT_SUPPORTED (a legal person: nothing was sent, which is no answer that nothing exists) or FAILED (its LOOK_UP_JUDGMENTS job "
        + "dead-lettered; problem is the job's JOB_ERROR code; POST /api/v1/cases/{caseId}/resume asks again as a new run). "
        + "revision is the one this run wrote, absent when it came to what the Case already held. "
        + "result holds complete, true exactly when incomplete is empty; incomplete, why a judgment naming the subject may exist all the same: what was not asked for "
        + "(JUDGMENT_LOOKUP_GAP: SUBJECT_KIND_NOT_SUPPORTED, NAME_NOT_SENT, PLATFORM_NOT_ANSWERING), then what the platform could not check, by the codes it answers (LOOKUP_INCOMPLETE in GET /api/v1/codes, "
        + "MORE_PAGES when JudgmentLookup:MaxJudgments was reached, and a further lookup takes the next ones; DOCUMENT_NOT_READ also when a judgment found could not be read now); "
        + "coverage, when the index of names was read and the days whose judgments had been collected; "
        + "leftOut, how many persons of the name were not compared because every value stated of them is three or more years from the birth year, at most "
        + "(a judgment read again during the lookup can count twice); and judgments[], each with its judgmentId, documentId and whether it was pinned. "
        + "The names and the birth year sent are not kept. A lookupId unknown or of another Case is 404.";
}

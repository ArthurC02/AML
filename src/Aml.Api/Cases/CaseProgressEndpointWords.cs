namespace Aml.Api.Cases;

internal static class CaseProgressEndpointWords
{
    public const string ChangesSummary = "The Cases that finished after a cursor, oldest first: read this instead of asking for every open Case";

    public const string ChangesDescription =
        "items[] holds one line each time a Case finished (progress FINISHED): caseId, triggerEventId, the result and revision effective then, and finishedAt; no name and no subject reference. "
        + "A Case that goes on (a resume, a re-analysis) and finishes again is listed again. result and revision are absent when the Case ended without a complete analysis. "
        + "problem is the JOB_ERROR code of the failed job that ended it: result is then an earlier one, and resume goes on. "
        + "Keep cursor and send it as after next time: every later finish follows it, and none is skipped or comes in before it. Without after the feed starts at the first finish. "
        + "Read on at once while items holds pageSize lines (1 to 100, 20 when left out); fewer means nothing more has finished yet.";

    public const string ResumeSummary = "Go on with whatever a finished Case has not checked: a failed job, or a source given up; 202 when queued, 200 when there is nothing to do";

    public const string ResumeDescription =
        "202 with progress RUNNING when a job was queued: the first analysis or re-analysis that failed is run again with the files it was sent; after a source given up or a step that failed, "
        + "the Case is analysed again with its latest input and then asks, as new runs, each source whose answer left something a new question may find. "
        + "200 with the Case as it is, and nothing queued, when it is RUNNING already or progress lists nothing that asking again may change: "
        + "SOURCE_NOT_CONFIGURED, NAME_NOT_SENT and a page that was refused stay as they are; a page is read again by naming it in pageUrls of a re-analysis. "
        + "Sent twice at once it queues once.";
}

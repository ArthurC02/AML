namespace Aml.Api.Cases;

internal static class CasesEndpointWords
{
    public const string CreateSummary = "Create a Case from the export files and run the first analysis; 201 when created, 200 when it already existed";

    public const string CreateDescription =
        "Send multipart form fields subjectRef, triggerEventId and files (案件資訊*.txt, 名單資料_<id>.txt, the customer or related-party files and any 新聞資訊_<id>.txt or 新聞資訊<n>_<id>.txt, "
        + "or the same pages as HTML), or JSON {subjectRef, triggerEventId, files: {name: text}} as one batch item. "
        + "documentIds (a repeated form field, or a JSON array) names received pages (POST /api/v1/documents) to screen the subject against as well: each person on a page whose name is EXACT "
        + "against the subject's becomes an alert with profileKey WEB:<documentId>-<n> (retrieval mode SOURCE_PAGE); every person is listed in the revision's pages, candidate or not. "
        + "The page version used is kept with the Case's input, so a re-analysis reads the same text. "
        + "A page still PENDING is DOCUMENT_NOT_READY (409); an unknown, REFUSED or FAILED page is DOCUMENT_UNUSABLE (400). "
        + "pageUrls (a repeated form field, or a JSON array, at most 500) gives the URLs of pages to screen the subject against without waiting for them: all are submitted in one call as "
        + "POST /api/v1/documents submits them, each page already READ is pinned in the first revision as a documentIds page is, and the Case is analysed at once; the pages still being read "
        + "are pinned by the Case's PIN_CASE_DOCUMENTS job once they settle (or CaseDocuments:MaxWaitMinutes has passed), as one new revision. "
        + "A URL that breaks a rule, or more than 500, refuses the request with 400 INVALID_REQUEST, errors[] giving each URL's index and the rule, never the URL. "
        + "The answer's pageUrls counts the pages pinned, still being read and not read; documentPinning is the Case's job (status PENDING or RUNNING while pages are being read); "
        + "each URL's outcome is the revision's result.requestedDocuments (page id, status, use). "
        + "The source URLs of every list Profile with an ADVERSE_MEDIA condition are read in the same way after the pageUrls, without being sent: the page is that Profile's attached news "
        + "and no candidate of its own; one that breaks a URL rule is left out and refuses nothing, and those of a Profile the list data alone excludes are not read. "
        + "searchList=true (a form field, or a JSON boolean) also searches the list database for the subject: every Profile holding the subject's document, or with an alias whose name key or "
        + "whole-name reading equals one of the subject's names, becomes an alert (retrieval mode INDEX_SEARCH), at most 100, the rest listed as not evaluated; "
        + "the candidates found and each one's Profile text are kept with the Case's input (名單搜尋.json, 名單資料_<id>.txt; the bank's file of a candidate-table row wins; "
        + "a Profile or news file for a Profile outside the table is INPUT_UNREADABLE, NOT_IN_CASE_TABLE), so a re-analysis screens the same candidates. "
        + "A 名單資料_<id> file whose body declares another Profile_ID is INPUT_UNREADABLE, PROFILE_ID_MISMATCH. "
        + "With searchList, a list still being imported answers 503 LIST_CHANGING with Retry-After; the same request can be sent again. "
        + "With Platform:Url set, a public-data platform that cannot be used (unreachable, past its timeout, a server error) does not stop the Case: it is analysed and a revision written with "
        + "what the bank holds, the pages of pageUrls and documentIds counted as still being read and the attached news marked as not read yet (newsDigests notRead, STAGE_NEWS_NOT_READ), "
        + "and the Case's PIN_CASE_DOCUMENTS job reads them once the platform answers, as a newer revision, for at most CaseDocuments:MaxWaitMinutes; "
        + "past it a last revision marks the news still not read as WAIT_OVER. The Case information and subject files stay required. "
        + "One Case per trigger event and subject: repeating the same triggerEventId and subjectRef returns the existing Case with 200; a Case whose first analysis failed has no revision yet "
        + "and is still being created, so the request that writes its first revision answers 201 with Location. Returns the Case summary with links to its alerts and its full revision. "
        + "Example: GC-03 gives result REVIEW with one alert, DJ:90000031, identityDecision PROBABLE_MATCH.";

    public const string ReanalyzeSummary = "Run a new analysis revision with updated input files; returns the Case summary";

    public const string ReanalyzeDescription =
        "Send the full set of export files again, as multipart, as for POST /api/v1/cases, when the bank files of an existing Case changed, with documentIds again for every received page the "
        + "revision is to use: a page is read as it is stored now, so a page fetched again since the last revision is used only here. "
        + "The adverse-news Profiles' source URLs are read as for POST /api/v1/cases, those still being read coming as one more revision. "
        + "searchList=true searches the list database again as it is now, as for POST /api/v1/cases; without it the revision has no list search; "
        + "a list still being imported answers 503 LIST_CHANGING with Retry-After. "
        + "With Platform:Url set, a public-data platform that cannot be used does not stop the analysis, as for POST /api/v1/cases: a page named again that the Case's latest input holds is "
        + "taken from there, and what the platform did not give is marked as not read yet and comes as one more revision. "
        + "When other analyses of the Case take its revision number at every attempt, the answer is 409 REVISION_CONFLICT and no revision is written; the same request can be sent again. "
        + "A revision that is not complete does not replace the effective result.";

    public const string FindSummary = "Find Cases by subject and/or trigger event, oldest first, one page at a time";

    public const string FindDescription =
        "Send JSON {subjectRef, triggerEventId, pageSize, pageToken} with subjectRef, triggerEventId or both; they travel in the body because URLs are logged. "
        + "Returns one page of Cases and nextPageToken when more follow; pass it back as pageToken. pageSize is 1 to 100, 20 when left out.";

    public const string GetSummary =
        "One Case: view=full (default) with the full record of its effective revision, view=summary with the result, a conclusion and one line per alert";

    public const string GetDescription =
        "view=full returns the Case and the full record of its effective revision: result, explanation, lineage and data quality, with identifier values. "
        + "Both views give documentPinning, the Case's PIN_CASE_DOCUMENTS job, when it was given pageUrls still being read. "
        + "view=summary holds no identifier values and, of personal data, only names; alerts are ordered by review priority, at most 10 are listed and the rest counted in omitted. "
        + "A result with no alert is not nobody found while judgmentLookup, the latest judgment lookup's status, complete, incomplete codes and coverage, is not complete, "
        + "or webSearch, the latest search's status, documentsNotRead and notAsked, is not COMPLETED with 0 and nothing not asked; each is absent when the Case never asked for one. "
        + "Both views give progress: state RUNNING (a newer revision is still to come: the result is not final) or FINISHED (the system reads nothing more by itself), the step (CASE_STEP) since when, "
        + "and notChecked, each source that was not, or not fully, checked with its reason: nothing there may be read as nothing found. "
        + "Example (view=summary): GC-03 gives result REVIEW with one alert, DJ:90000031, identityDecision PROBABLE_MATCH.";

    public const string GetAlertSummary =
        "One alert of the effective revision (or ?revision=): view=detail (default) with the full explanation, view=summary without compared values";

    public const string GetAlertDescription =
        "view=detail returns the alert explanation with the compared subject and Profile values. view=summary gives the decisive evidence, reason codes and wouldChangeIf without values. "
        + "wouldChangeIf names the stage 3 row a comparable document or full DOB would move the identity decision to; it never states an external result. "
        + "Codes are explained at /api/v1/codes/{code}. "
        + "Example (view=summary): GC-03 alert 1 has sourceConditions [OFFICIAL_WANTED_LIST], identityDecision PROBABLE_MATCH at stage 3 row 4 and pairResult REVIEW.";

    public const string ListRevisionsSummary = "Every analysis revision: time, result, whether it is effective and how many changes it made";

    public const string ListRevisionsDescription = "The analysis history of a Case and which revision is effective.";

    public const string GetRevisionSummary = "The full record of one revision: result, explanation, lineage and data quality";

    public const string GetRevisionDescription =
        "The audit record: nothing is left out, so it holds identifier values. Lineage gives the input file hashes, the Profile versions and the rule versions. "
        + "Field meanings are in /api/v1/schemas/revision, codes at /api/v1/codes/{code}.";
}

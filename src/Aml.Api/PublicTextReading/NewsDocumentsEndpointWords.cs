namespace Aml.Api.PublicTextReading;

internal static class NewsDocumentsEndpointWords
{
    public static readonly string Submit = $"Takes 1 to {DocumentRequest.MaxUrls} URLs; no urls, an empty list or more is INVALID_REQUEST. "
        + "Each URL is canonicalised (lower-case host without a trailing dot, no default port, no fragment, no utm_* parameter); documentId is its whole SHA-256 as 64 lower-case hex digits. "
        + "The answer is 200 {documents}, one entry per URL in the request's order, the same URL twice one page answered at both places: "
        + "{receipt} with the page's documentId, url, status, requestedAt, problem and fetchedAt (never its text or persons: GET /api/v1/documents/{documentId} answers the page), "
        + "or {rule} for a URL that is not absolute http(s), holds a user name or password, uses another port, has a host that is no host name or is over 2,048 characters "
        + "(the rule, never the URL; nothing queued for it). "
        + "A kept page READ is answered as stored whatever its age, and any other outcome (REFUSED, FAILED) fetched within a day; "
        + "otherwise the page is PENDING, its FETCH_PAGE job queued now or already today (a page has at most one job a UTC day, which tries again after a transient problem). "
        + "The job fetches through the URL guard (every request and redirect hop must resolve to public addresses only, port 80 or 443, no credentials), "
        + "follows robots.txt and reads the main text; the job payload holds the page id and URL only. "
        + "Asking again with the same URLs, or GET /api/v1/documents/{documentId}, shows when pending pages settled. "
        + "With Platform:Url set the public-data platform fetches, reads and keeps the pages (their jobs run there; all URLs of the request in one call), "
        + "and a platform that cannot be reached or does not answer in time is 503 PLATFORM_UNAVAILABLE.";

    public const string Stored = "Each person is read by the rules of the news digest, and by the news models and stage models when configured: "
        + "profileKey (WEB:<documentId>-<n>), name and the forms written, roles, party, every mention's offset in the text, and the legal stage with its basis (and each stage reader when models vote). "
        + "view=summary (default) leaves out the text, the identifiers written next to a name, the stated age, birth dates and gender, the events and the readers' quotes; "
        + "view=full adds them, each identifier and event with its offset. A page decides nothing: it is not matched against anyone here. "
        + "A problem is a DOCUMENT_PROBLEM code in /api/v1/codes, or, for a FAILED page whose FETCH_PAGE job was dead-lettered, that job's JOB_ERROR code "
        + "(TIMEOUT, EXCEPTION:<type>, LEASE_EXPIRED, RELEASE_LIMIT, INVALID_PAYLOAD, JOB_NOT_ON_THIS_HOST). "
        + "jobId and batchId name the FETCH_PAGE job the page is queued under and its batch (POST /api/v1/batches/{batchId}/rerun reruns a dead one). "
        + "With Platform:Url set the page is asked of the public-data platform, its job runs there and jobId and batchId are left out, "
        + "and a platform that cannot be reached or does not answer in time is 503 PLATFORM_UNAVAILABLE.";
}

namespace Aml.Api.Cases;

internal static class CaseSearchesEndpointWords
{
    public const string SearchSummary = "Search the web for the Case's subject: queue a SEARCH_WEB job that searches, reads the pages found and re-analyses the Case";

    public const string SearchDescription =
        "202 with Location /api/v1/cases/{caseId}/searches/{searchId} and the run QUEUED with its SEARCH_WEB job (jobId, batchId; GET /api/v1/batches/{batchId}); "
        + "each call is a new run with its own random searchId. "
        + "The job builds the queries from the subject's names alone (cleaned of quotes, invisible and control characters; as written, the Traditional form, at most two romanised names; "
        + "each quoted, with one fixed keyword list; at most Search:MaxQueries; a form holding a search operator, fewer than two letters or over 100 characters is recorded FORM_REFUSED, "
        + "one holding four or more digits in total TOO_MANY_DIGITS, neither sent), "
        + "sends each to the configured search provider (Search:Provider, its settings in docs/feature/external-sources.md#grounding-search-source-3; the answer's cited web sources are the "
        + "results, each of the provider's redirect links resolved to its real URL; reads the first 10 results of each query and keeps those whose canonical URL's host is on "
        + "Search:AllowedHosts, once per canonical URL, and fetches or reuses each kept page; "
        + "with Platform:Url set, each query string and the count alone go to the public-data platform's searchWeb, which does all of this with its own provider and allowlist and answers the "
        + "results with their page ids, and the run's provider is recorded as platform), "
        + "storing the run after each query so a retried attempt repeats none already answered, and waits for the pages at most Search:MaxWaitMinutes (default 60) after the search. "
        + "It then re-analyses the Case as a new revision (retrieval mode SOURCE_SEARCH) with the pages read whose final URL after redirects is still on the allowlist and not judged "
        + "NOT_NEGATIVE, and with how many pages it could not read. The job payload holds the search id only. An unknown Case, or one without an analysis, is 404. "
        + "A Case whose pages are still being read, or that came with news (attached, or by address), every page of it read and every pair concluded, is 409 SEARCH_NOT_NEEDED: "
        + "nothing is queued, since each search is paid for. "
        + "A host with no search provider (Search:Provider unset and no Platform:Url) answers 501 SEARCH_NOT_CONFIGURED. "
        + "While no query was answered and the platform (unreachable, past Platform:TimeoutSeconds, a 5xx, or no provider on it: 501), the provider or this host's settings at the provider stand in the way, "
        + "the job is deferred without spending an attempt, until CaseWorkflow:MaxWaitHours (default 4) after the request; once a query was answered it is retried under Batch:MaxAttempts. "
        + "Past either, the queries left are recorded with the reason and the Case goes on with what was found. "
        + "A query the provider refused is recorded PROVIDER_REFUSED and the others are still asked.";

    public const string NotConfigured = "This host has no web search provider configured, so it searches nothing.";

    public const string NotConfiguredFix =
        "Set Search:Provider with the provider's settings (docs/feature/external-sources.md#grounding-search-source-3), or Platform:Url to search through the public-data platform; "
        + "until then screen the customer against received pages (POST /api/v1/documents, documentIds).";

    public const string NotNeededFix =
        "Ask again once the pages are read; a concluded Case needs no search, and one is taken when an analysis leaves a pair in REVIEW or a page unread.";
}

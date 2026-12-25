using Aml.Contracts.PublicTextReading;
using Aml.Core.PublicTextReading.Pages;
using Aml.Core.SharedKernel.Ids;
using Aml.Hosting.Host;
using Aml.Infra.PublicTextReading.Platform;
using Aml.Platform.Host;
using Aml.Services.PublicTextReading.Pages;
using Microsoft.AspNetCore.Http.HttpResults;

namespace Aml.Platform.PublicTextReading;

/// <summary>platform-contract.md#operations. A URL travels in the body, never in the platform's own URL.</summary>
internal static class DocumentsEndpoints
{
    public const string Tag = "Documents";

    private const string Route = "/v1/documents";

    private static readonly string StreamFix = $"\"waitSeconds\" from 0 to {GetDocumentsRequest.MaxWaitSeconds} (absent: 0), \"includeText\" true for the pages' texts (absent: false), and no other field.";

    private static readonly string UrlsFix = $"Send {{\"urls\": [\"…\"]}} with 1 to {ReadUrlsRequest.MaxUrls} URLs, each an absolute http or https URL, without a user name "
        + $"or password, on port 80 or 443, of at most {PageUrl.MaxLength} characters; optionally {StreamFix}";

    private static readonly string PageIdsFix = $"Send {{\"pageIds\": [\"…\"]}} with 1 to {GetDocumentsRequest.MaxPageIds} page ids; optionally {StreamFix}";

    /// <summary>Of the lines after the head, the same for every operation that answers pages.</summary>
    public static readonly string LinesDescription = "a page line {schemaVersion: 2, pageId, document} for every page already settled (READ, REFUSED, FAILED: document as getDocument answers it, "
        + "with its text only when includeText is true: a page's text is untrusted and a caller that need not check quotes against it leaves it out); then, while waitSeconds (0 to "
        + $"{GetDocumentsRequest.MaxWaitSeconds}, absent: 0) has not passed, a page line for each page that settles meanwhile; whenever no line was written for "
        + $"{GetDocumentsRequest.HeartbeatInterval.TotalSeconds:0} seconds, a heartbeat line {{schemaVersion: 2, waiting}}, the ids not yet answered, which answers nothing; then the last line "
        + "{schemaVersion: 2, end: true, complete, pending}: pending the ids still PENDING, complete true exactly when there are none. A stream without its last line was cut off: an error after "
        + "the status was sent cannot change it, so the stream just ends. Every fetch goes on whatever becomes of the connection, and getDocuments with the page ids goes on from there. ";

    public const string HeadAloneDescription = "A request that accepts application/json and nothing else is answered with the head line's object alone, and no page is read for it. ";

    /// <summary>What reading the request's body may refuse, of every operation that answers pages.</summary>
    public const string RefusedDescription = "A waitSeconds out of its range is INVALID_REQUEST (RANGE); a body that is not readable JSON (MALFORMED) or has another field than these, matched by case "
        + "(UNKNOWN_FIELD), is INVALID_REQUEST with a fixed detail, and a body that is not application/json is HTTP_ERROR (415).";

    public static void MapDocuments(this IEndpointRouteBuilder app)
    {
        app.MapPost(Route, ReadUrlsAsync)
        .Accepts<ReadUrlsRequest>("application/json")
        .WithSummary("News by URL: the URLs received, then their pages streamed a page a line as they settle")
        .WithDescription($"200 {GetDocumentsRequest.MediaType}, one JSON object a line, each written as soon as it is known; the schema is that of one line. The head line first, {{schemaVersion: 2, pages}}, "
            + "one entry per URL in the request's order; the same URL twice is one page, answered at both places. "
            + "Each URL is canonicalised (lower-case host without a trailing dot, no default port, no fragment, no utm_* parameter); pageId is its whole SHA-256 as 64 lower-case hex digits. "
            + "An entry is {receipt}: the page's pageId, url, status, requestedAt, and its problem and fetchedAt when it has them. "
            + "A page is answered as stored when it is reused: a page READ whatever its age, and any other outcome (REFUSED, FAILED) "
            + "fetched within a day; else it is PENDING, its FETCH_PAGE job queued now or already today (a page has at most one job a UTC day, which tries again after a transient problem). "
            + "The job here fetches it through the URL guard (every request and redirect hop must resolve to public addresses only, port 80 or 443, no credentials), "
            + "follows robots.txt, reads the main text and keeps the page and its reading. "
            + "A URL that is not absolute http(s), holds a user name or password, uses another port, has a host that is no host name or is over 2,048 characters is the entry {rule} naming the rule, never the URL, "
            + "and nothing is queued for it. Then, for the accepted pages, " + LinesDescription + HeadAloneDescription
            + $"No urls, an empty list or more than {ReadUrlsRequest.MaxUrls} URLs is INVALID_REQUEST. " + RefusedDescription)
        .ProducesBodyProblems(StatusCodes.Status503ServiceUnavailable)
        .WithName(PlatformSubmission.ReadUrls)
        .WithTags(Tag);

        app.MapPost(Route + "/lookup", GetDocumentsAsync)
        .Accepts<GetDocumentsRequest>("application/json")
        .WithSummary("Pages by their ids, streamed a page a line as they settle: how an answer cut off, or not waited for, is gone on with")
        .WithDescription($"200 {GetDocumentsRequest.MediaType}: the status and headers are sent at once, then one JSON object a line, each written as soon as it is known; "
            + "the schema is that of one line. For the pages of readUrls and of searchWeb alike, each distinct id once: a line with document null for an id no page has (also a searchWeb page past the "
            + "bound it is held to, and an id that is not 64 lower-case hex digits, or null, named \"\"), and " + LinesDescription
            + $"No pageIds, an empty list or more than {GetDocumentsRequest.MaxPageIds} ids is INVALID_REQUEST (COUNT). " + RefusedDescription + " Nothing is compared with anyone here.")
        .ProducesBodyProblems()
        .WithName(PlatformDocuments.GetDocuments)
        .WithTags(Tag);

        app.MapGet(Route + "/{pageId}", GetDocumentAsync)
        .WithSummary("A page's evidence: status, persons, stated values, events and readers, never its text")
        .WithDescription("The page as stored but for its text, {schemaVersion: 2, document}, with its source (WEB_PAGE or JUDGMENT) and its documentKey, by which it is cited: PENDING while its job runs, then READ with the persons it names (each with profileKey "
            + "<documentKey>-<n>, forms, roles, party, mentions, identifiers, stated age, birth dates and gender, legal stage with its basis and each stage reader, events), "
            + "or REFUSED or FAILED with its problem (a PAGE_PROBLEM code, or the JOB_ERROR code of the page's dead-lettered FETCH_PAGE job: TIMEOUT, EXCEPTION:<type>, "
            + "LEASE_EXPIRED, RELEASE_LIMIT, INVALID_PAYLOAD, JOB_NOT_ON_THIS_HOST). Without the job's ids. The text is answered by getDocuments with includeText. "
            + "A pageId that is not 64 lower-case hex digits, or no page, is 404. Nothing is compared with anyone here.")
        .ProducesOwnProblems(StatusCodes.Status404NotFound)
        .WithName(PlatformDocuments.GetDocument)
        .WithTags(Tag);
    }

    /// <summary>What evidence-api asks of search (platform-contract.md#three-services): the head line's JSON at once.</summary>
    public static void MapSubmission(this IEndpointRouteBuilder app) =>
        app.MapPost("/" + PlatformSubmission.Internal, SubmitAsync).WithName("submitUrls").ExcludeFromDescription();

    private static async Task<Results<DocumentStream, ProblemHttpResult>> ReadUrlsAsync(HttpRequest http, IPageSubmission submission, PageReceiver pages, TimeProvider clock, CancellationToken ct)
    {
        var (request, head, refused) = await ReceiveAsync(http, submission, ct);
        if (refused is not null) return refused;
        return DocumentStream.Under(head, head!.Pages.Select(p => p.Receipt?.PageId).OfType<PageId>(), pages, clock, request!.WaitSeconds, request.IncludeText, ct);
    }

    private static async Task<Results<Ok<ReadUrlsResponse>, ProblemHttpResult>> SubmitAsync(HttpRequest http, PageReceiver pages, CancellationToken ct)
    {
        var (_, head, refused) = await ReceiveAsync(http, pages, ct);
        return refused is not null ? refused : TypedResults.Ok(head);
    }

    private static async Task<(ReadUrlsRequest? Request, ReadUrlsResponse? Head, ProblemHttpResult? Refused)> ReceiveAsync(HttpRequest http, IPageSubmission submission, CancellationToken ct)
    {
        var (request, refused) = await RequestBody.ReadAsync<ReadUrlsRequest>(http, UrlsFix, ct);
        refused ??= Refused("urls", request?.Urls?.Count, ReadUrlsRequest.MaxUrls, UrlsFix) ?? WaitRefused(request!.WaitSeconds, UrlsFix);
        return refused is not null ? (null, null, refused)
            : (request, new ReadUrlsResponse(DocumentResponse.CurrentSchemaVersion, await submission.ReceiveAsync(request!.Urls!, ct)), null);
    }

    private static async Task<Results<DocumentStream, ProblemHttpResult>> GetDocumentsAsync(HttpRequest http, PageReceiver pages, TimeProvider clock, CancellationToken ct)
    {
        var (request, refused) = await RequestBody.ReadAsync<GetDocumentsRequest>(http, PageIdsFix, ct);
        refused ??= Refused("pageIds", request?.PageIds?.Count, GetDocumentsRequest.MaxPageIds, PageIdsFix) ?? WaitRefused(request!.WaitSeconds, PageIdsFix);
        if (refused is not null) return refused;
        IReadOnlyList<string> ids = [.. request!.PageIds!.Select(id => id ?? "")];
        IReadOnlyList<PageId> shaped = [.. ids.Select(id => PageId.TryParse(id, out var pageId) ? pageId : (PageId?)null).OfType<PageId>()];
        return new DocumentStream(ids, DocumentStream.Pages(pages, shaped, request.WaitSeconds, request.IncludeText, ct), clock);
    }

    // Only a page id's shape is ever looked up; any other path segment is 404 as an unknown page is.
    private static async Task<Results<Ok<DocumentResponse>, NotFound>> GetDocumentAsync(string pageId, PageReceiver pages, CancellationToken ct) =>
        !PageId.TryParse(pageId, out var id) || DocumentStream.Evidence(await pages.GetAsync(id, ct)) is not { } page ? TypedResults.NotFound() : TypedResults.Ok(DocumentResponse.Of(page));

    public static ProblemHttpResult? WaitRefused(int? waitSeconds, string fix) => waitSeconds is < 0 or > GetDocumentsRequest.MaxWaitSeconds
        ? ProblemResponses.Of(ProblemResponses.InvalidRequest, "The request's waitSeconds is out of its range.", fix, new { parameter = "waitSeconds", problem = "RANGE" })
        : null;

    private static ProblemHttpResult? Refused(string parameter, int? count, int max, string fix) => count switch
    {
        null or 0 => ProblemResponses.Of(ProblemResponses.InvalidRequest, $"The request has no {parameter}.", fix, new { parameter, problem = "MISSING" }),
        { } n when n > max => ProblemResponses.Of(ProblemResponses.InvalidRequest, $"The request has more {parameter} than one request takes.", fix, new { parameter, problem = "COUNT" }),
        _ => null,
    };
}

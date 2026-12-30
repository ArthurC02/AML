using Aml.Contracts.PublicTextReading;
using Aml.Core.PublicTextReading.Documents;
using Aml.Core.SharedKernel.Ids;
using Aml.Hosting.Host;
using Aml.Infra.PublicTextReading.Platform;
using Aml.Platform.Host;
using Aml.Services.PublicTextReading.Documents;
using Microsoft.AspNetCore.Http.HttpResults;

namespace Aml.Platform.PublicTextReading;

internal static class DocumentsEndpoints
{
    public const string Tag = "Documents";

    private const string Route = "/v1/documents";

    private static readonly string StreamFix = $"\"waitSeconds\" from 0 to {GetDocumentsRequest.MaxWaitSeconds} (absent: 0), \"includeText\" true for the documents' texts (absent: false), and no other field.";

    private static readonly string UrlsFix = $"Send {{\"urls\": [\"…\"]}} with 1 to {ReadUrlsRequest.MaxUrls} URLs, each an absolute http or https URL, without a user name "
        + $"or password, on port 80 or 443, of at most {PageUrl.MaxLength} characters; optionally {StreamFix}";

    private static readonly string DocumentIdsFix = $"Send {{\"documentIds\": [\"…\"]}} with 1 to {GetDocumentsRequest.MaxDocumentIds} document ids; optionally {StreamFix}";

    public static readonly string LinesDescription = "a document line {documentId, document} for every document already settled (READ, REFUSED, FAILED: document as getDocument answers it, "
        + "with its text only when includeText is true: a document's text is untrusted and a caller that need not check quotes against it leaves it out); then, while waitSeconds (0 to "
        + $"{GetDocumentsRequest.MaxWaitSeconds}, absent: 0) has not passed, a document line for each document that settles meanwhile; whenever no line was written for "
        + $"{GetDocumentsRequest.HeartbeatInterval.TotalSeconds:0} seconds, a heartbeat line {{waiting}}, the ids not yet answered, which answers nothing; then the last line "
        + "{end: true, complete, pending}: pending the ids still PENDING, complete true exactly when there are none. A stream without its last line was cut off: an error after "
        + "the status was sent cannot change it, so the stream just ends. Every fetch goes on whatever becomes of the connection, and getDocuments with the document ids goes on from there. ";

    public const string HeadAloneDescription = "A request that accepts application/json and nothing else is answered with the head line's object alone, and no document is read for it. ";

    public const string RefusedDescription = "A waitSeconds out of its range is INVALID_REQUEST (RANGE); a body that is not readable JSON (MALFORMED) or has another field than these, matched by case "
        + "(UNKNOWN_FIELD), is INVALID_REQUEST with a fixed detail, and a body that is not application/json is HTTP_ERROR (415). A caller without the right to the operation, or to the documents' texts "
        + "it asks for, is 403 CALLER_NOT_ALLOWED, and nothing of the request is done.";

    public static void MapDocuments(this IEndpointRouteBuilder app)
    {
        app.MapReadUrls();
        app.MapGetDocuments();
        app.MapGetDocument();
    }

    private static void MapReadUrls(this IEndpointRouteBuilder app) =>
        app.MapPost(Route, ReadUrlsAsync)
        .Accepts<ReadUrlsRequest>("application/json")
        .WithSummary("News by URL: the URLs received, then their documents streamed a document a line as they settle")
        .WithDescription($"Use it to have news pages fetched and read when their URLs are known. 200 {GetDocumentsRequest.MediaType}, one JSON object a line, each written as soon as it is known; the schema is that of one line. The head line first, {{documents}}, "
            + "one entry per URL in the request's order; the same URL twice is one document, answered at both places. "
            + "Each URL is canonicalised (lower-case host without a trailing dot, no default port, no fragment, no utm_* parameter); documentId is its whole SHA-256 as 64 lower-case hex digits. "
            + "An entry is {receipt}: the document's documentId, url, status, requestedAt, and its problem and fetchedAt when it has them. "
            + "A document is answered as stored when it is reused: a document READ whatever its age, and any other outcome (REFUSED, FAILED) "
            + "fetched within a day; else it is PENDING, its FETCH_PAGE job queued now or already today (a document has at most one job a UTC day, which tries again after a transient problem). "
            + "The job here fetches it through the URL guard (every request and redirect hop must resolve to public addresses only, port 80 or 443, no credentials), "
            + "follows robots.txt, reads the main text and keeps the document and its reading. "
            + "A URL that is not absolute http(s), holds a user name or password, uses another port, has a host that is no host name or is over 2,048 characters is the entry {rule} naming the rule, never the URL, "
            + "and nothing is queued for it. Then, for the accepted documents, " + LinesDescription + HeadAloneDescription
            + $"No urls, an empty list or more than {ReadUrlsRequest.MaxUrls} URLs is INVALID_REQUEST. " + RefusedDescription)
        .WithMetadata(new AnswerHead(typeof(ReadUrlsResponse)))
        .ProducesBodyProblems(StatusCodes.Status503ServiceUnavailable)
        .WithName(PlatformSubmission.ReadUrls)
        .WithTags(Tag);

    private static void MapGetDocuments(this IEndpointRouteBuilder app) =>
        app.MapPost(Route + "/lookup", GetDocumentsAsync)
        .Accepts<GetDocumentsRequest>("application/json")
        .WithSummary("Documents by their ids, streamed a document a line as they settle: how an answer cut off, or not waited for, is gone on with")
        .WithDescription($"Use it for the evidence of many documents, or to wait for those still PENDING; getDocument answers one as plain JSON. 200 {GetDocumentsRequest.MediaType}: the status and headers are sent at once, then one JSON object a line, each written as soon as it is known; "
            + "the schema is that of one line. For the documents of readUrls and of searchWeb alike, each distinct id once: a line with document null for an id no document has (also a searchWeb document past the "
            + "bound it is held to, and an id that is not 64 lower-case hex digits, or null, named \"\"), and " + LinesDescription
            + $"No documentIds, an empty list or more than {GetDocumentsRequest.MaxDocumentIds} ids is INVALID_REQUEST (COUNT). " + RefusedDescription + " Nothing is compared with anyone here.")
        .ProducesBodyProblems()
        .WithName(PlatformDocuments.GetDocuments)
        .WithTags(Tag);

    private static void MapGetDocument(this IEndpointRouteBuilder app) =>
        app.MapGet(Route + "/{documentId}", GetDocumentAsync)
        .WithSummary("A document's evidence: status, persons, stated values and events, never its text")
        .WithDescription("Use it after readUrls or searchWeb gave a documentId; while the document is PENDING, ask again after some seconds. The document as stored but for its text, {document}, with its source (WEB_PAGE or JUDGMENT) and its documentKey, by which it is cited: PENDING while its job runs, then READ with the persons it names (each with profileKey "
            + "<documentKey>-<n>, forms, roles, party, mentions, identifiers, stated age, birth dates and gender, legal stage by the rules with its basis, events), "
            + "or REFUSED or FAILED with its problem (a DOCUMENT_PROBLEM code, or the JOB_ERROR code of the document's dead-lettered FETCH_PAGE job: TIMEOUT, EXCEPTION:<type>, "
            + "LEASE_EXPIRED, RELEASE_LIMIT, INVALID_PAYLOAD, JOB_NOT_ON_THIS_HOST). Without the job's ids. The text is answered by getDocuments with includeText. "
            + "A documentId that is not 64 lower-case hex digits, or no document, is 404: submit the page's URL with readUrls. Nothing is compared with anyone here.")
        .ProducesOwnProblems(StatusCodes.Status404NotFound)
        .WithName(PlatformDocuments.GetDocument)
        .WithTags(Tag);

    public static void MapSubmission(this IEndpointRouteBuilder app) =>
        app.MapPost("/" + PlatformSubmission.Internal, SubmitAsync).WithName("submitUrls").ExcludeFromDescription();

    private static async Task<Results<AnswerStream<DocumentLine>, ProblemHttpResult>> ReadUrlsAsync(HttpRequest http, IDocumentSubmission submission, DocumentReceiver documents, CancellationToken ct)
    {
        var (request, refused) = await UrlsAsync(http, ct);
        if (refused is not null) return refused;
        var head = new ReadUrlsResponse(await submission.ReceiveAsync(request!.Urls!, ct));
        List<DocumentId> ids = [.. head.Documents.Select(p => p.Receipt?.DocumentId).OfType<DocumentId>().Distinct()];
        var settled = documents.GetAllAsync(ids, TimeSpan.FromSeconds(request.WaitSeconds ?? 0), ct);
        return DocumentStream.Under(head, ids, DocumentStream.Shown(settled, request.IncludeText));
    }

    private static async Task<Results<Ok<ReadUrlsResponse>, ProblemHttpResult>> SubmitAsync(HttpRequest http, DocumentReceiver documents, CancellationToken ct)
    {
        var (request, refused) = await UrlsAsync(http, ct);
        if (refused is not null) return refused;
        return TypedResults.Ok(new ReadUrlsResponse(await documents.ReceiveAsync(request!.Urls!, ct)));
    }

    private static async Task<(ReadUrlsRequest? Request, ProblemHttpResult? Refused)> UrlsAsync(HttpRequest http, CancellationToken ct)
    {
        var (request, refused) = await RequestBody.ReadAsync<ReadUrlsRequest>(http, UrlsFix, ct);
        refused ??= Refused("urls", RequestBody.CountProblem(request?.Urls?.Count, ReadUrlsRequest.MaxUrls), UrlsFix) ?? WaitRefused(request!.WaitSeconds, UrlsFix);
        RequestUse.Of(http.HttpContext).Units = request?.Urls?.Count;
        return (request, refused ?? CallerChecks.TextRefused(http, request!.IncludeText));
    }

    private static async Task<Results<AnswerStream<DocumentLine>, ProblemHttpResult>> GetDocumentsAsync(HttpRequest http, DocumentReceiver documents, CancellationToken ct)
    {
        var (request, refused) = await RequestBody.ReadAsync<GetDocumentsRequest>(http, DocumentIdsFix, ct);
        refused ??= Refused("documentIds", RequestBody.CountProblem(request?.DocumentIds?.Count, GetDocumentsRequest.MaxDocumentIds), DocumentIdsFix) ?? WaitRefused(request!.WaitSeconds, DocumentIdsFix);
        refused ??= CallerChecks.TextRefused(http, request!.IncludeText);
        RequestUse.Of(http.HttpContext).Units = request?.DocumentIds?.Count;
        if (refused is not null) return refused;
        IReadOnlyList<string> ids = [.. request!.DocumentIds!.Select(id => id ?? "")];
        List<DocumentId> shaped = [.. ids.Select(id => DocumentId.TryParse(id, out var documentId) ? documentId : (DocumentId?)null).OfType<DocumentId>()];
        var settled = documents.GetAllAsync(shaped, TimeSpan.FromSeconds(request.WaitSeconds ?? 0), ct);
        return DocumentStream.Of(ids, DocumentStream.Shown(settled, request.IncludeText));
    }

    private static async Task<Results<Ok<DocumentResponse>, NotFound>> GetDocumentAsync(string documentId, HttpContext context, DocumentReceiver documents, CancellationToken ct)
    {
        RequestUse.Of(context).Units = 1;
        return !DocumentId.TryParse(documentId, out var id) || DocumentStream.Evidence(await documents.GetAsync(id, ct)) is not { } document ? TypedResults.NotFound() : TypedResults.Ok(new DocumentResponse(document));
    }

    public static ProblemHttpResult? WaitRefused(int? waitSeconds, string fix) => waitSeconds is < 0 or > GetDocumentsRequest.MaxWaitSeconds
        ? ProblemResponses.Invalid("The request's waitSeconds is out of its range.", fix, new { parameter = "waitSeconds", problem = "RANGE" })
        : null;

    private static ProblemHttpResult? Refused(string parameter, string? problem, string fix)
    {
        if (problem is null) return null;
        var title = problem == "MISSING" ? $"The request has no {parameter}." : $"The request has more {parameter} than one request takes.";
        return ProblemResponses.Invalid(title, fix, new { parameter, problem });
    }
}

using System.Text.Json;
using Aml.Core.Cases;
using Aml.Core.Pages;
using Aml.Hosting;
using Aml.Infra.Platform;
using Aml.Services;
using Microsoft.AspNetCore.Http.HttpResults;

namespace Aml.Platform;

/// <summary><c>readUrls</c>, <c>getDocument</c>, <c>getDocuments</c> and <c>releaseDocument</c> (platform-contract.md): the
/// URLs of one request fetched, read and kept here by FETCH_PAGE jobs (a transient page, the grounding search's, only until
/// released, else the one-day bound: platform-contract.md, transient pages), pages asked for by their ids, and a transient
/// page released. A URL travels in the body, never in the platform's own URL.</summary>
internal static class DocumentsEndpoints
{
    public const string Tag = "Documents";

    private const string Route = "/v1/documents";

    private static readonly string UrlsFix = $"Send {{\"urls\": [\"…\"]}} with 1 to {ReadUrlsRequest.MaxUrls} URLs, each an absolute http or https URL, without a user name "
        + $"or password, on port 80 or 443, of at most {PageUrl.MaxLength} characters.";

    private static readonly string PageIdsFix = $"Send {{\"pageIds\": [\"…\"], \"waitSeconds\": n}} with 1 to {GetDocumentsRequest.MaxPageIds} page ids and a wait of 0 to "
        + $"{GetDocumentsRequest.MaxWaitSeconds} seconds (absent: 0).";

    public static void MapDocuments(this IEndpointRouteBuilder app)
    {
        app.MapPost(Route, async Task<Results<Ok<ReadUrlsResponse>, ProblemHttpResult>> (HttpRequest http, PageService pages, CancellationToken ct) =>
        {
            var (request, refused) = await ReadAsync<ReadUrlsRequest>(http, UrlsFix, ct);
            if (refused is not null) return refused;
            if (Refused("urls", request?.Urls?.Count, ReadUrlsRequest.MaxUrls, UrlsFix) is { } wrong) return wrong;
            return TypedResults.Ok(new ReadUrlsResponse(DocumentResponse.CurrentSchemaVersion, await pages.ReceiveAsync(request!.Urls!, request.Transient == true, ct)));
        })
        .Accepts<ReadUrlsRequest>("application/json")
        .WithSummary("Receive the URLs of one request: each page's receipt, as stored when it is reused, else its fetch queued")
        .WithDescription("Each URL is canonicalised (lower-case host, no default port, no fragment, no utm_* parameter); pageId is its whole SHA-256 as 64 lower-case hex digits. "
            + "The answer is 200 {schemaVersion: 2, pages}, one entry per URL in the request's order; the same URL twice is one page, answered at both places. "
            + "An entry is {receipt}: the page's pageId, url, status, requestedAt, and its problem and fetchedAt when it has them, never its text or reading (getDocuments answers the page). "
            + "A page is answered as stored when it is reused: a kept page READ whatever its age, and any other outcome (REFUSED, FAILED, a transient page's READ) "
            + "fetched within a day; else it is PENDING, its FETCH_PAGE job queued now or already today (a URL is fetched at most once a day). "
            + "The job here fetches it through the URL guard (every request and redirect hop must resolve to public addresses only, port 80 or 443, no credentials), "
            + "follows robots.txt, reads the main text and keeps the page and its reading. Asking again with the same URLs answers each page's receipt as stored now; "
            + "getDocuments with waitSeconds answers the pages as they settle. "
            + "A URL that is not absolute http(s), holds a user name or password, uses another port or is over 2,048 characters is the entry {rule} naming the rule, never the URL, "
            + "and nothing is queued for it. transient: true (pages the bank's grounding search kept; absent or false: received URLs) holds a page only until releaseDocument removes it, "
            + "else until the one-day bound does (run with the next readUrls or releaseDocument; never while PENDING); a page submitted without it, before or after, is kept. "
            + $"No urls, an empty list or more than {ReadUrlsRequest.MaxUrls} URLs is INVALID_REQUEST; a body that is not readable JSON is INVALID_REQUEST with a fixed detail, "
            + "and a body that is not application/json is HTTP_ERROR (415).")
        .WithName("readUrls")
        .WithTags(Tag);

        app.MapPost(Route + "/lookup", async Task<Results<DocumentStream, ProblemHttpResult>> (HttpRequest http, PageService pages, TimeProvider clock, CancellationToken ct) =>
        {
            var (request, refused) = await ReadAsync<GetDocumentsRequest>(http, PageIdsFix, ct);
            if (refused is not null) return refused;
            if (Refused("pageIds", request?.PageIds?.Count, GetDocumentsRequest.MaxPageIds, PageIdsFix) is { } wrong) return wrong;
            if (request!.WaitSeconds is < 0 or > GetDocumentsRequest.MaxWaitSeconds)
                return ProblemResponses.Of(ProblemResponses.InvalidRequest, "The request's waitSeconds is out of its range.", PageIdsFix, new { parameter = "waitSeconds", problem = "RANGE" });
            IReadOnlyList<string> ids = [.. request.PageIds!.Select(id => id ?? "")];
            return new DocumentStream(ids, pages.GetAllAsync(ids, TimeSpan.FromSeconds(request.WaitSeconds ?? 0), ct), clock);
        })
        .Accepts<GetDocumentsRequest>("application/json")
        .WithSummary("The received pages of one request by their ids, streamed a page a line as they settle")
        .WithDescription($"200 {GetDocumentsRequest.MediaType}: the status and headers are sent at once, then one JSON object a line, each written as soon as it is known; "
            + "the schema is that of one line, one of three shapes. First a page line {schemaVersion: 2, pageId, document} "
            + "for every page already settled (READ, REFUSED, FAILED: the page as getDocument answers its document) and every id no page has (document null; also an id that is "
            + "not 64 lower-case hex digits, or null, named \"\"), each distinct id once; then, while waitSeconds (absent: 0) has not passed, a page line for each page that settles "
            + $"meanwhile; whenever no line was written for {DocumentLines.HeartbeatInterval.TotalSeconds:0} seconds, a heartbeat line {{schemaVersion: 2, waiting}}, the ids not yet answered, "
            + "which answers nothing; then the last line {schemaVersion: 2, complete: true, pending}, the ids still PENDING. A stream without its last line is incomplete: an error after "
            + "the status was sent cannot change it, so the stream just ends. The fetches are FETCH_PAGE jobs queued by readUrls; a caller that goes away stops the writing only, "
            + $"and asking again answers the pages as they then stand. No pageIds, an empty list or more than {GetDocumentsRequest.MaxPageIds} ids is INVALID_REQUEST (COUNT), "
            + $"and so is a waitSeconds below 0 or above {GetDocumentsRequest.MaxWaitSeconds} (RANGE); a body that is not readable JSON is INVALID_REQUEST with a fixed detail, "
            + "and a body that is not application/json is HTTP_ERROR (415). Nothing is compared with anyone here.")
        .WithName("getDocuments")
        .WithTags(Tag);

        // Only a page id's shape is ever looked up; any other path segment is 404 as an unknown page is.
        app.MapGet(Route + "/{pageId}", async Task<Results<Ok<DocumentResponse>, NotFound>> (string pageId, PageService pages, CancellationToken ct) =>
            !PageUrl.IsPageId(pageId) || await pages.GetAsync(pageId, ct) is not { } page ? TypedResults.NotFound() : TypedResults.Ok(new DocumentResponse(DocumentResponse.CurrentSchemaVersion, Bare(page))))
        .WithSummary("A received page in full: status, text, persons, stated values, events and readers")
        .WithDescription("The page as stored, {schemaVersion: 2, document}: PENDING while its job runs, then READ with its text and the persons it names (each with profileKey "
            + "WEB:<pageId>-<n>, forms, roles, party, mentions, identifiers, stated age, birth dates and gender, legal stage with its basis and each stage reader, events), "
            + "or REFUSED or FAILED with its problem (a PAGE_PROBLEM code, or the JOB_ERROR code of the page's dead-lettered FETCH_PAGE job: TIMEOUT, EXCEPTION:<type>, "
            + "LEASE_EXPIRED, RELEASE_LIMIT, INVALID_PAYLOAD, JOB_NOT_ON_THIS_HOST). Without the job's ids. A pageId that is not 64 lower-case hex digits, or no page, is 404. "
            + "Nothing is compared with anyone here.")
        .WithName("getDocument")
        .WithTags(Tag);

        // Always 204: whether a page was there, transient or kept, is not told.
        app.MapDelete(Route + "/{pageId}", async Task<NoContent> (string pageId, PageService pages, CancellationToken ct) =>
        {
            await pages.ReleaseAsync([pageId], ct);
            return TypedResults.NoContent();
        })
        .WithSummary("Release a transient page: the bank has taken it")
        .WithDescription("Removes the page and its fetch jobs when it was submitted with transient: true only and is no longer PENDING (a PENDING page is left to the one-day bound). "
            + "A kept page, a page still PENDING, an unknown pageId and a pageId that is not 64 lower-case hex digits are left as they are. Always 204 with no body, so the "
            + "call can be repeated.")
        .WithName("releaseDocument")
        .WithTags(Tag);
    }

    // Read here, not bound by the framework: a parser's message quotes the character it stopped at, and the framework logs it
    // with the exception. An unreadable body gets a fixed answer, and nothing of it is logged.
    private static async Task<(T? Request, ProblemHttpResult? Refused)> ReadAsync<T>(HttpRequest http, string fix, CancellationToken ct)
    {
        if (!http.HasJsonContentType())
            return (default, ProblemResponses.Of(StatusCodes.Status415UnsupportedMediaType, ProblemResponses.HttpError, "The body is not JSON.",
                "Send the body as application/json.", new { parameter = "body", problem = "TYPE" }));
        try
        {
            return (await JsonSerializer.DeserializeAsync<T>(http.Body, CaseJson.Options, ct), null);
        }
        catch (JsonException)
        {
            return (default, ProblemResponses.Of(ProblemResponses.InvalidRequest, "The body is not readable JSON.", fix, new { parameter = "body", problem = "MALFORMED" }));
        }
    }

    // The list of one request refused whole: absent or empty (MISSING), or over its cap (COUNT).
    private static ProblemHttpResult? Refused(string parameter, int? count, int max, string fix) => count switch
    {
        null or 0 => ProblemResponses.Of(ProblemResponses.InvalidRequest, $"The request has no {parameter}.", fix, new { parameter, problem = "MISSING" }),
        { } n when n > max => ProblemResponses.Of(ProblemResponses.InvalidRequest, $"The request has more {parameter} than one request takes.", fix, new { parameter, problem = "COUNT" }),
        _ => null,
    };

    // The page as stored; its job ran here and its ids mean nothing to the bank's job table.
    private static PageRecord Bare(PageRecord page) => page with { JobId = null, BatchId = null };
}

/// <summary>The getDocuments answer: the status and headers sent at once, then the pages as <see cref="PageService"/> yields
/// them, written out by <see cref="DocumentLines"/> (the wire's lines and heartbeat), each flushed. Holds no rule.</summary>
internal sealed class DocumentStream(IReadOnlyList<string> pageIds, IAsyncEnumerable<SettledPage> pages, TimeProvider clock)
    : IResult, Microsoft.AspNetCore.Http.Metadata.IEndpointMetadataProvider
{
    public async Task ExecuteAsync(HttpContext httpContext)
    {
        httpContext.Response.StatusCode = StatusCodes.Status200OK;
        httpContext.Response.ContentType = GetDocumentsRequest.MediaType;
        await httpContext.Response.StartAsync(httpContext.RequestAborted);
        await DocumentLines.WriteAsync(httpContext.Response.Body, pageIds, pages, clock, httpContext.RequestAborted);
    }

    // The media type; its schema, one of the three line shapes, is set by AddDocumentLinesSchema.
    public static void PopulateMetadata(System.Reflection.MethodInfo method, EndpointBuilder builder) =>
        builder.Metadata.Add(new Microsoft.AspNetCore.Http.ProducesResponseTypeMetadata(StatusCodes.Status200OK, typeof(DocumentLine), [GetDocumentsRequest.MediaType]));

    /// <summary>The OpenAPI schema of the getDocuments answer: one line, which is one of a page line, a heartbeat and the last line.</summary>
    public static void AddDocumentLinesSchema(IServiceCollection services) =>
        services.Configure<Microsoft.AspNetCore.OpenApi.OpenApiOptions>("v1", o => o.AddOperationTransformer(async (operation, context, ct) =>
        {
            if (operation.OperationId != "getDocuments" || operation.Responses is null || !operation.Responses.TryGetValue("200", out var answer)
                || answer.Content is null || !answer.Content.TryGetValue(GetDocumentsRequest.MediaType, out var media))
                return;
            // Each shape a component, the answer one of them: the page line's page is the getDocument answer's PageRecord.
            var document = context.Document!;
            var shapes = new List<Microsoft.OpenApi.IOpenApiSchema>();
            foreach (var type in new[] { typeof(DocumentLine), typeof(DocumentsWaiting), typeof(DocumentsEnd) })
            {
                if (document.Components?.Schemas?.ContainsKey(type.Name) != true)
                    document.AddComponent(type.Name, await context.GetOrCreateSchemaAsync(type, null, ct));
                shapes.Add(new Microsoft.OpenApi.OpenApiSchemaReference(type.Name, document));
            }
            media.Schema = new Microsoft.OpenApi.OpenApiSchema { OneOf = shapes };
        }));
}

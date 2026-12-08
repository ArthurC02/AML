using System.Text.Json;
using Aml.Core.Cases;
using Aml.Core.Pages;
using Aml.Hosting;
using Aml.Infra.Platform;
using Aml.Services;
using Microsoft.AspNetCore.Http.HttpResults;

namespace Aml.Platform;

/// <summary><c>readUrl</c> and <c>getDocument</c> (platform-contract.md): a received URL fetched, read and kept here by a
/// FETCH_PAGE job, and the page asked for by its id. The URL travels in the body, never in the platform's own URL.</summary>
internal static class DocumentsEndpoints
{
    public const string Tag = "Documents";

    private const string Route = "/v1/documents";

    private static readonly string Fix = "Send {\"url\": \"…\"} with an absolute http or https URL, without a user name or password, on port 80 or 443, "
        + $"of at most {PageUrl.MaxLength} characters.";

    public static void MapDocuments(this IEndpointRouteBuilder app)
    {
        app.MapPost(Route, async Task<Results<Ok<DocumentResponse>, Accepted<DocumentResponse>, ProblemHttpResult>> (HttpRequest http, PageService pages, CancellationToken ct) =>
        {
            // Read here, not bound by the framework: a parser's message quotes the character it stopped at, and the framework
            // logs it with the exception. An unreadable body gets a fixed answer, and nothing of it is logged.
            if (!http.HasJsonContentType())
                return ProblemResponses.Of(StatusCodes.Status415UnsupportedMediaType, ProblemResponses.HttpError, "The body is not JSON.",
                    "Send the body as application/json.", new { parameter = "body", problem = "TYPE" });
            ReadUrlRequest? request;
            try
            {
                request = await JsonSerializer.DeserializeAsync<ReadUrlRequest>(http.Body, CaseJson.Options, ct);
            }
            catch (JsonException)
            {
                return ProblemResponses.Of(ProblemResponses.InvalidRequest, "The body is not readable JSON.", Fix, new { parameter = "body", problem = "MALFORMED" });
            }
            var (canonical, broken) = PageUrl.Read(request?.Url);
            if (canonical is null)
                return ProblemResponses.Of(ProblemResponses.InvalidRequest, $"The URL cannot be fetched: {broken}.", Fix, new { parameter = "url", rule = broken });
            var (page, queued) = await pages.SubmitAsync(canonical, ct);
            var answer = Answer(page);
            return queued ? TypedResults.Accepted($"{Route}/{page.PageId}", answer) : TypedResults.Ok(answer);
        })
        .Accepts<ReadUrlRequest>("application/json")
        .WithSummary("Receive a URL: the page as stored when fetched within a day, else queue its fetch")
        .WithDescription("The URL is canonicalised (lower-case host, no default port, no fragment, no utm_* parameter); pageId is its whole SHA-256 as 64 lower-case hex digits. "
            + "A page whose outcome (READ, REFUSED or FAILED) was fetched within a day is 200 with it in full. Otherwise 202 with Location /v1/documents/{pageId} and the page PENDING: "
            + "a FETCH_PAGE job here fetches it through the URL guard (every request and redirect hop must resolve to public addresses only, port 80 or 443, no credentials), "
            + "follows robots.txt, reads the main text and keeps the page and its reading; a URL is fetched at most once a day. The answer is {schemaVersion: 1, document}: the page "
            + "record as stored, without the job's ids. A URL that is not absolute http(s), holds a user name or password, uses another port or is over 2,048 characters is "
            + "INVALID_REQUEST naming the rule, never the URL; a body that is not readable JSON is INVALID_REQUEST with a fixed detail, and a body that is not application/json is HTTP_ERROR (415).")
        .WithName("readUrl")
        .WithTags(Tag);

        // Only a page id's shape is ever looked up; any other path segment is 404 as an unknown page is.
        app.MapGet(Route + "/{pageId}", async Task<Results<Ok<DocumentResponse>, NotFound>> (string pageId, PageService pages, CancellationToken ct) =>
            !PageUrl.IsPageId(pageId) || await pages.GetAsync(pageId, ct) is not { } page ? TypedResults.NotFound() : TypedResults.Ok(Answer(page)))
        .WithSummary("A received page in full: status, text, persons, stated values, events and readers")
        .WithDescription("The page as stored, {schemaVersion: 1, document}: PENDING while its job runs, then READ with its text and the persons it names (each with profileKey "
            + "WEB:<pageId>-<n>, forms, roles, party, mentions, identifiers, stated age, birth dates and gender, legal stage with its basis and each stage reader, events), "
            + "or REFUSED or FAILED with its problem (a PAGE_PROBLEM code, or the JOB_ERROR code of the page's dead-lettered FETCH_PAGE job: TIMEOUT, EXCEPTION:<type>, "
            + "LEASE_EXPIRED, RELEASE_LIMIT, INVALID_PAYLOAD, JOB_NOT_ON_THIS_HOST). Without the job's ids. A pageId that is not 64 lower-case hex digits, or no page, is 404. "
            + "Nothing is compared with anyone here.")
        .WithName("getDocument")
        .WithTags(Tag);
    }

    // The page as stored; its job ran here and its ids mean nothing to the bank's job table.
    private static DocumentResponse Answer(PageRecord page) => new(DocumentResponse.CurrentSchemaVersion, page with { JobId = null, BatchId = null });
}

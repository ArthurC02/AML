using System.Text.Json.Serialization;
using Aml.Api.Host;
using Aml.Contracts.PublicTextReading;
using Aml.Core.PublicTextReading.Pages;
using Aml.Core.SharedKernel.Ids;
using Aml.Hosting.Host;
using Aml.Services.Ports;
using Aml.Services.PublicTextReading.Pages;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;

namespace Aml.Api.PublicTextReading;

internal static class PagesEndpoints
{
    public static void MapPages(this IEndpointRouteBuilder app)
    {
        var pages = app.MapGroup("/pages");

        pages.MapPost("/", FetchPagesAsync)
        .WithSummary("Receive the URLs of one request: each page's receipt, as stored when it is reused, else a FETCH_PAGE job queued")
        .WithDescription($"Takes 1 to {PageRequest.MaxUrls} URLs; no urls, an empty list or more is INVALID_REQUEST. Each URL is canonicalised (lower-case host without a trailing dot, no default port, no fragment, no utm_* parameter); pageId is its whole SHA-256 as 64 lower-case hex digits. The answer is 200 {{pages}}, one entry per URL in the request's order, the same URL twice one page answered at both places: {{receipt}} with the page's pageId, url, status, requestedAt, problem and fetchedAt (never its text or persons: GET /api/v1/pages/{{pageId}} answers the page), or {{rule}} for a URL that is not absolute http(s), holds a user name or password, uses another port, has a host that is no host name or is over 2,048 characters (the rule, never the URL; nothing queued for it). A kept page READ is answered as stored whatever its age, and any other outcome (REFUSED, FAILED) fetched within a day; otherwise the page is PENDING, its FETCH_PAGE job queued now or already today (a page has at most one job a UTC day, which tries again after a transient problem). The job fetches through the URL guard (every request and redirect hop must resolve to public addresses only, port 80 or 443, no credentials), follows robots.txt and reads the main text; the job payload holds the page id and URL only. Asking again with the same URLs, or GET /api/v1/pages/{{pageId}}, shows when pending pages settled. With Platform:Url set the public-data platform fetches, reads and keeps the pages (their jobs run there; all URLs of the request in one call), and a platform that cannot be reached or does not answer in time is 503 PLATFORM_UNAVAILABLE.")
        .WithName("fetchPages")
        .WithTags(Tags.Sources)
        .ProducesProblems(400, 408, 413, 415, 503);

        pages.MapGet("/{pageId}", GetPageAsync)
        .WithSummary("A received page: status (PENDING, READ, REFUSED or FAILED with its problem) and, once READ, the persons it names")
        .WithDescription("Each person is read by the rules of the news digest, and by the news models and stage models when configured: profileKey (WEB:<pageId>-<n>), name and the forms written, roles, party, every mention's offset in the text, and the legal stage with its basis (and each stage reader when models vote). view=summary (default) leaves out the text, the identifiers written next to a name, the stated age, birth dates and gender, the events and the readers' quotes; view=full adds them, each identifier and event with its offset. A page decides nothing: it is not matched against anyone here. A problem is a PAGE_PROBLEM code in /api/v1/codes, or, for a FAILED page whose FETCH_PAGE job was dead-lettered, that job's JOB_ERROR code (TIMEOUT, EXCEPTION:<type>, LEASE_EXPIRED, RELEASE_LIMIT, INVALID_PAYLOAD, JOB_NOT_ON_THIS_HOST). jobId and batchId name the FETCH_PAGE job the page is queued under and its batch (POST /api/v1/batches/{batchId}/rerun reruns a dead one). With Platform:Url set the page is asked of the public-data platform, its job runs there and jobId and batchId are left out, and a platform that cannot be reached or does not answer in time is 503 PLATFORM_UNAVAILABLE.")
        .WithName("getPage")
        .WithTags(Tags.Sources)
        .ProducesProblems(400, 404, 503);
    }

    private static async Task<Results<Ok<PagesReceived>, ProblemHttpResult>> FetchPagesAsync(PageRequest request, IReceivedPages service, CancellationToken ct)
    {
        if (request.Urls is not { Count: > 0 and <= PageRequest.MaxUrls } urls)
            return Problems.Of(Problems.InvalidRequest, $"Send 1 to {PageRequest.MaxUrls} URLs.",
                $"Send {{\"urls\": [\"…\"]}} with 1 to {PageRequest.MaxUrls} URLs, each an absolute http or https URL, without a user name or password, on port 80 or 443, of at most {PageUrl.MaxLength} characters.",
                new { parameter = "urls", problem = request.Urls is { Count: > 0 } ? "COUNT" : "MISSING" });
        return TypedResults.Ok(new PagesReceived(await service.ReceiveAsync(urls, ct)));
    }

    // PageReceiver is composed only where this host keeps the pages; with Platform:Url the page comes without a job.
    private static async Task<Results<Ok<ReceivedPage>, NotFound, ProblemHttpResult>> GetPageAsync(string pageId, string? view, IReceivedPages service,
        [FromServices] PageReceiver? local, CancellationToken ct)
    {
        if (view is not (null or "summary" or "full"))
            return Problems.Of(Problems.InvalidRequest, $"Unknown view '{view}'.", "Send view=summary (default) or view=full.", new { parameter = "view" });
        // Bound as text, so an id of another shape is the unknown page's 404, not a binding failure.
        if (!PageId.TryParse(pageId, out var id)) return TypedResults.NotFound();
        var found = local is not null ? await local.GetWithJobAsync(id, ct)
            : await service.GetAsync(id, ct) is { } platformPage ? new PageUnderJob(platformPage, null, null) : null;
        if (found is null) return TypedResults.NotFound();
        return TypedResults.Ok(new ReceivedPage(view == "full" ? found.Page : PageReadings.Summary(found.Page), found.JobId, found.BatchId));
    }
}

/// <summary>The page with the job it is queued under, which the page record does not hold (external-sources.md#received-url-source-2).</summary>
internal sealed record ReceivedPage : PageRecord
{
    public ReceivedPage(PageRecord page, JobId? jobId, BatchId? batchId) : base(page) => (JobId, BatchId) = (jobId, batchId);

    // How JSON reads it: its parameters are the page's positional ones, so the schema requires what PageRecord's does.
    [JsonConstructor]
    private ReceivedPage(PageId pageId, string url, PageStatus status, DateTimeOffset requestedAt, JobId? jobId, BatchId? batchId)
        : this(new PageRecord(pageId, url, status, requestedAt), jobId, batchId) { }

    public JobId? JobId { get; init; }

    public BatchId? BatchId { get; init; }
}

/// <summary>The URLs of one request; at most <see cref="MaxUrls"/>, what the platform's readUrls takes in one request.</summary>
internal sealed record PageRequest(IReadOnlyList<string?>? Urls)
{
    public const int MaxUrls = ReadUrlsRequest.MaxUrls;
}

/// <summary>One entry per URL of the request, in its order.</summary>
internal sealed record PagesReceived(IReadOnlyList<ReceivedUrl> Pages);

using Aml.Contracts.PublicTextReading;
using Aml.Contracts.Search;
using Aml.Core.Search;
using Aml.Core.SharedKernel.Ids;
using Aml.Hosting.Host;
using Aml.Infra.Search.Platform;
using Aml.Platform.Host;
using Aml.Platform.PublicTextReading;
using Aml.Services.PublicTextReading.Pages;
using Microsoft.AspNetCore.Http.HttpResults;

namespace Aml.Platform.Search;

/// <summary>The query may hold a customer's name form: it is never logged, traced, stored or answered back.</summary>
internal static class SearchesEndpoints
{
    public const string Tag = "Searches";

    public const string NotConfigured = WebSearchCodes.NotConfigured;
    public const string Unavailable = WebSearchCodes.Unavailable;
    public const string Rejected = WebSearchCodes.Rejected;
    public const string ProviderFault = WebSearchCodes.ProviderFault;

    private static readonly string Fix = $"Send {{\"query\": \"…\", \"count\": {SearchWebRequest.MaxCount}}}: a query of at most {SearchWebRequest.MaxQueryLength} characters, "
        + $"not blank, a count from 1 to {SearchWebRequest.MaxCount}, optionally \"waitSeconds\" from 0 to {GetDocumentsRequest.MaxWaitSeconds} (absent: 0) and \"includeText\" (absent: false), and no other field.";

    public static void MapSearches(this IEndpointRouteBuilder app)
    {
        var search = app.ServiceProvider.GetService<IGroundingSearch>();
        app.MapPost("/" + PlatformSearch.Contract, (HttpRequest http, PageReceiver pages, TimeProvider clock, CancellationToken ct) => SearchWebAsync(search, http, pages, clock, ct))
        .Accepts<SearchWebRequest>("application/json")
        .WithSummary("Grounding Search, in one call: the results of one query, then the evidence of the pages kept, streamed a page a line as they settle")
        .WithDescription($"The body is {{query, count, waitSeconds, includeText}}: one query string, any, and how many results, 1 to {SearchWebRequest.MaxCount}. The query is asked of this host's provider "
            + "(Search:Provider, its settings in docs/feature/external-sources.md#grounding-search-source-3; its cited web sources the results, each of its redirect links resolved here to its real URL "
            + "through the URL guard), within its time limit (Search:TimeoutSeconds); each result is judged by this host's allowlist (Search:AllowedHosts) and the pages of those kept are fetched and read as "
            + $"readUrls' are. The answer is 200 {GetDocumentsRequest.MediaType}, one JSON object a line; the schema is that of one line. The head line first, {{schemaVersion: 1, results, allowedHosts, searchSuggestions}}: "
            + $"results in rank order (rank from 1, at most count) with url (the real URL, cut to {SearchFilter.MaxUrlLength} characters; absent when none was given or resolved), title (cut to "
            + $"{SearchFilter.MaxTitleLength} characters), unresolved (URL_NOT_ALLOWED, UNREACHABLE, TOO_MANY_REDIRECTS or HTTP_STATUS:<n>, when the provider's link gave no URL), outcome (KEPT; "
            + "NOT_ALLOWED, the host not on the allowlist; DUPLICATE_URL, a page an earlier result kept; URL_REFUSED, no page URL; LINK_UNRESOLVED; NOT_SUBMITTED, one to keep whose page could not "
            + "be submitted after the provider had answered, so it is not read) and, when KEPT, its pageId; allowedHosts, the allowlist in force; "
            + "no snippet; and searchSuggestions, the provider's HTML block, returned as data: this system never renders it, and a consumer must sanitise it before rendering. Then, for the pages kept, "
            + DocumentsEndpoints.LinesDescription + DocumentsEndpoints.HeadAloneDescription
            + $"A page only searches submitted is not kept: it is removed {PageReceiver.TransientFor.TotalMinutes:0} minutes after its latest request, never while PENDING; one readUrls also received stays. "
            + "Nothing of the query is kept, logged or traced. A refusal comes before the head, with its status. A missing or blank query, a query over "
            + $"{SearchWebRequest.MaxQueryLength} characters, or a missing count or one out of range is INVALID_REQUEST naming the parameter, never its value. " + DocumentsEndpoints.RefusedDescription
            + " A host with no provider answers 501 SEARCH_NOT_CONFIGURED without reading the body; a provider that cannot answer now (unreachable, past its time limit, 408, 429, 5xx, an "
            + "answer it cannot read, a 400 it cannot classify) 503 SEARCH_UNAVAILABLE; a provider that refuses the query (a 400 INVALID_ARGUMENT naming no host "
            + "reason, the query blocked) 422 SEARCH_REJECTED; a provider that refuses this host (401, 403, 404, another 4xx, a 400 FAILED_PRECONDITION or naming a "
            + "host reason such as API_KEY_INVALID, a key that is no header value) 424 SEARCH_PROVIDER_FAULT.")
        .ProducesBodyProblems(StatusCodes.Status422UnprocessableEntity, StatusCodes.Status424FailedDependency, StatusCodes.Status501NotImplemented, StatusCodes.Status503ServiceUnavailable)
        .WithName(PlatformSearch.SearchWeb)
        .WithTags(Tag);
    }

    /// <summary>What evidence-api asks of search (platform-contract.md#three-services): the head line's JSON at once.</summary>
    public static void MapInternalSearch(this IEndpointRouteBuilder app) =>
        app.MapPost("/" + PlatformSearch.Internal, SearchAsync).WithName("searchAndSubmit").ExcludeFromDescription();

    private static async Task<Results<DocumentStream, ProblemHttpResult>> SearchWebAsync(IGroundingSearch? search, HttpRequest http, PageReceiver pages, TimeProvider clock, CancellationToken ct)
    {
        // Without a provider the body is not even read.
        if (search is null)
            return ProblemResponses.Of(StatusCodes.Status501NotImplemented, NotConfigured, "This host has no web search provider configured, so it searches nothing.",
                "Set Search:Provider with the provider's settings on the platform (docs/feature/external-sources.md#grounding-search-source-3).", new { problem = NotConfigured });
        var (request, head, refused) = await AskAsync(search, http, ct);
        if (refused is not null) return refused;
        return DocumentStream.Under(head, head!.Results.Select(r => r.PageId).OfType<PageId>(), pages, clock, request!.WaitSeconds, request.IncludeText, ct);
    }

    private static async Task<Results<Ok<SearchWebResponse>, ProblemHttpResult>> SearchAsync(HttpRequest http, IGroundingSearch search, CancellationToken ct)
    {
        var (_, head, refused) = await AskAsync(search, http, ct);
        return refused is not null ? refused : TypedResults.Ok(head);
    }

    private static async Task<(SearchWebRequest? Request, SearchWebResponse? Head, ProblemHttpResult? Refused)> AskAsync(IGroundingSearch search, HttpRequest http, CancellationToken ct)
    {
        var (request, refused) = await RequestBody.ReadAsync<SearchWebRequest>(http, Fix, ct);
        if (refused is null && Errors(request) is { Count: > 0 } errors)
            refused = ProblemResponses.Of(ProblemResponses.InvalidRequest, "The request cannot be searched.", Fix, [.. errors]);
        refused ??= DocumentsEndpoints.WaitRefused(request!.WaitSeconds, Fix);
        if (refused is not null) return (null, null, refused);
        // The provider's exceptions are neither passed on nor logged.
        try
        {
            return (request, SearchWebResponse.Of(await search.SearchAsync(request!.Query!, request.Count!.Value, ct)), null);
        }
        catch (Exception e) when (Problem(e) is not null)
        {
            return (null, null, Problem(e));
        }
    }

    private static ProblemHttpResult? Problem(Exception e) => e switch
    {
        WebSearchUnavailableException => ProblemResponses.Of(StatusCodes.Status503ServiceUnavailable, Unavailable, "The web search provider could not answer now.",
            "Send the same request again later.", new { problem = Unavailable }),
        WebSearchRejectedException => ProblemResponses.Of(StatusCodes.Status422UnprocessableEntity, Rejected, "The web search provider refused the query.",
            "The same query is refused again; do not resend it.", new { problem = Rejected }),
        WebSearchProviderFaultException => ProblemResponses.Of(StatusCodes.Status424FailedDependency, ProviderFault, "The web search provider refused this host's request: its key, model, project or region.",
            "Fix the platform's search provider settings (docs/feature/external-sources.md#grounding-search-source-3) or the provider account; every query meets it until then.", new { problem = ProviderFault }),
        _ => null,
    };

    // Never a value of the request.
    private static List<object> Errors(SearchWebRequest? request)
    {
        var errors = new List<object>();
        if (string.IsNullOrWhiteSpace(request?.Query)) errors.Add(new { parameter = "query", problem = "MISSING" });
        else if (request.Query.Length > SearchWebRequest.MaxQueryLength) errors.Add(new { parameter = "query", problem = "SIZE" });
        if (request?.Count is not { } count) errors.Add(new { parameter = "count", problem = "MISSING" });
        else if (count is < 1 or > SearchWebRequest.MaxCount) errors.Add(new { parameter = "count", problem = "RANGE" });
        return errors;
    }
}

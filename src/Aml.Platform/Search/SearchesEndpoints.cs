using System.Text.Json;
using Aml.Contracts.Json;
using Aml.Contracts.Search;
using Aml.Core.Search;
using Aml.Hosting.Host;
using Microsoft.AspNetCore.Http.HttpResults;

namespace Aml.Platform.Search;

/// <summary>The query holds a customer's name form: it is never logged, traced, stored or answered back.</summary>
internal static class SearchesEndpoints
{
    public const string Tag = "Searches";

    public const string NotConfigured = WebSearchCodes.NotConfigured;
    public const string Unavailable = WebSearchCodes.Unavailable;
    public const string Rejected = WebSearchCodes.Rejected;
    public const string ProviderFault = WebSearchCodes.ProviderFault;

    private static readonly string Fix = $"Send {{\"query\": \"…\", \"count\": {SearchWebRequest.MaxCount}}}: a query of at most {SearchWebRequest.MaxQueryLength} characters, "
        + $"not blank, and a count from 1 to {SearchWebRequest.MaxCount}.";

    public static void MapSearches(this IEndpointRouteBuilder app)
    {
        var search = app.ServiceProvider.GetService<IWebSearch>();
        app.MapPost("/v1/searches", async Task<Results<Ok<SearchWebResponse>, ProblemHttpResult>> (HttpRequest http, CancellationToken ct) =>
        {
            // Without a provider the body is not even read.
            if (search is null)
                return ProblemResponses.Of(StatusCodes.Status501NotImplemented, NotConfigured, "This host has no web search provider configured, so it searches nothing.",
                    "Set Search:Provider with the provider's settings on the platform (docs/feature/external-sources.md#grounding-search-source-3).", new { problem = NotConfigured });
            // Not bound by the framework, which logs a parser's message quoting the character it stopped at.
            if (!http.HasJsonContentType())
                return ProblemResponses.Of(StatusCodes.Status415UnsupportedMediaType, ProblemResponses.HttpError, "The body is not JSON.",
                    "Send the body as application/json.", new { parameter = "body", problem = "TYPE" });
            SearchWebRequest? request;
            try
            {
                request = await JsonSerializer.DeserializeAsync<SearchWebRequest>(http.Body, AmlJson.Options, ct);
            }
            catch (JsonException)
            {
                return ProblemResponses.Of(ProblemResponses.InvalidRequest, "The body is not readable JSON.", Fix, new { parameter = "body", problem = "MALFORMED" });
            }
            if (Errors(request) is { Count: > 0 } errors)
                return ProblemResponses.Of(ProblemResponses.InvalidRequest, "The request cannot be searched.", Fix, [.. errors]);
            // The provider's exceptions are neither passed on nor logged.
            try
            {
                return TypedResults.Ok(SearchWebResponse.Of(await search.SearchAsync(request!.Query!, request.Count!.Value, ct)));
            }
            catch (WebSearchUnavailableException)
            {
                return ProblemResponses.Of(StatusCodes.Status503ServiceUnavailable, Unavailable, "The web search provider could not answer now.",
                    "Send the same request again later.", new { problem = Unavailable });
            }
            catch (WebSearchRejectedException)
            {
                return ProblemResponses.Of(StatusCodes.Status422UnprocessableEntity, Rejected, "The web search provider refused the query.",
                    "The same query is refused again; do not resend it.", new { problem = Rejected });
            }
            catch (WebSearchProviderFaultException)
            {
                return ProblemResponses.Of(StatusCodes.Status424FailedDependency, ProviderFault, "The web search provider refused this host's request: its key, model, project or region.",
                    "Fix the platform's search provider settings (docs/feature/external-sources.md#grounding-search-source-3) or the provider account; every query meets it until then.", new { problem = ProviderFault });
            }
        })
        .Accepts<SearchWebRequest>("application/json")
        .WithSummary("Search the web for one query: the provider's ranked results, nothing kept")
        .WithDescription("The body is {query, count}: one query string (a name form quoted with a fixed keyword list, as the bank builds it) and how many results, "
            + $"1 to {SearchWebRequest.MaxCount}; nothing else is sent but the request id: no Case, no customer field, no trace context. The query is asked of this host's provider "
            + "(the configured search provider, Search:Provider, its settings in docs/feature/external-sources.md#grounding-search-source-3; its cited web sources the results, each of its redirect links resolved here to its real URL "
            + "through the URL guard), within its time limit (Search:TimeoutSeconds). The answer, with schemaVersion 1, gives results in rank order (rank from 1, at most "
            + $"count): url (the real URL, cut to {SearchWebResponse.MaxUrlLength} characters; absent when none was given or resolved), title (cut to "
            + $"{SearchWebResponse.MaxTitleLength} characters) and unresolved (URL_NOT_ALLOWED, UNREACHABLE, TOO_MANY_REDIRECTS or HTTP_STATUS:<n>, when the provider's "
            + "link gave no URL); no snippet; and searchSuggestions, the provider's HTML block, returned as data: this system never renders it, and a consumer must "
            + "sanitise it before rendering. Nothing is filtered here: the bank applies its allowlist and fetches the pages it keeps through readUrls. Answered "
            + "synchronously; nothing of the request or the answer is kept, logged or traced but the request id. A missing or blank query, a query over "
            + $"{SearchWebRequest.MaxQueryLength} characters, or a missing count or one out of range is INVALID_REQUEST naming the parameter, never its value; a body "
            + "that is not readable JSON is INVALID_REQUEST with a fixed detail, and a body that is not application/json is HTTP_ERROR (415). A host with no provider "
            + "answers 501 SEARCH_NOT_CONFIGURED without reading the body; a provider that cannot answer now (unreachable, past its time limit, 408, 429, 5xx, an "
            + "answer it cannot read, a 400 it cannot classify) 503 SEARCH_UNAVAILABLE; a provider that refuses the query (a 400 INVALID_ARGUMENT naming no host "
            + "reason, the query blocked) 422 SEARCH_REJECTED; a provider that refuses this host (401, 403, 404, another 4xx, a 400 FAILED_PRECONDITION or naming a "
            + "host reason such as API_KEY_INVALID, a key that is no header value) 424 SEARCH_PROVIDER_FAULT.")
        .WithName("searchWeb")
        .WithTags(Tag);
    }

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

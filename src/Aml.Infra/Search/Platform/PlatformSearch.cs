using System.Net;
using System.Text.Json;
using Aml.Contracts.Search;
using Aml.Core.PublicTextReading.Pages;
using Aml.Core.Search;
using Aml.Infra.Platform;

namespace Aml.Infra.Search.Platform;

/// <summary>The Grounding Search over HTTP: the bank's client of <c>searchWeb</c>, of whose answer it reads the results alone, and
/// evidence-api's of its own search service (platform-contract.md#three-services). Nothing leaves but the query and the count. A
/// refusal is the exception the orchestration in process would throw.</summary>
public sealed class PlatformSearch(HttpClient http, string path, TimeSpan timeout, TimeProvider clock, Action<int?, TimeSpan>? observe = null) : IGroundingSearch
{
    public const string SearchWeb = "searchWeb";

    /// <summary>searchWeb's own path, and the search service's.</summary>
    public const string Contract = "v1/searches", Internal = "internal/searches";

    /// <summary>Which provider the platform asked is the platform's setting.</summary>
    public string Provider => "platform";

    public async Task<GroundingAnswer> SearchAsync(string query, int count, CancellationToken ct)
    {
        IWebSearch.Require(query, count);
        using var message = PlatformCall.Request(HttpMethod.Post, path, JsonSerializer.Serialize(new SearchWebRequest(query, count), PlatformJson.Outbound));
        using var head = await PlatformCall.HeadAsync(http, message, SearchWeb, timeout, clock, observe, ct, Refusal).ConfigureAwait(false);
        return Answer(head, count);
    }

    private static Exception? Refusal(HttpStatusCode status, string? code) => (status, code) switch
    {
        (HttpStatusCode.FailedDependency, _) => new WebSearchProviderFaultException("The platform's search provider refused the platform's request (424)."),
        (HttpStatusCode.UnprocessableEntity, _) => new WebSearchRejectedException("The platform's search provider refused the query (422)."),
        (HttpStatusCode.ServiceUnavailable, WebSearchCodes.Unavailable) => new WebSearchUnavailableException("The platform's search provider could not answer now (503)."),
        _ => null,
    };

    private static GroundingAnswer Answer(JsonDocument answer, int count)
    {
        PlatformAnswer.RequireSchemaVersion(answer.RootElement, SearchWebResponse.CurrentSchemaVersion);
        if (PlatformAnswer.Absent(answer.RootElement, typeof(SearchWebResponse)) is { } absent) throw new InvalidDataException($"The platform's search answer lacks a valid {absent}.");
        var read = PlatformAnswer.Read<SearchWebResponse>(answer, SearchWeb) ?? throw new InvalidDataException("The platform's search answer lacks a valid $.");
        if ((PlatformAnswer.Invalid(read) ?? Unfaithful(read, count)) is { } at) throw new InvalidDataException($"The platform's search answer holds no valid value at {at}.");
        return new GroundingAnswer([.. read.Results.Select(r => new FoundResult(r.Rank, r.Url, r.Title, r.Unresolved, r.Outcome, r.PageId))], read.AllowedHosts, read.SearchSuggestions);
    }

    // The path of the first value the orchestration cannot have given (external-sources.md#grounding-search-source-3).
    private static string? Unfaithful(SearchWebResponse answer, int count)
    {
        if (answer.Results.Count > count) return "$.results";
        if (answer.AllowedHosts.Any(h => PageHosts.Entry(h) != h)) return "$.allowedHosts";
        // The outcomes and page ids are what the platform's rule gives for its own list: judged again, they must come out the same.
        var judged = SearchFilter.Judge(answer.Results.Select(r => new WebSearchResult(r.Rank, r.Url, r.Title, null, r.Unresolved)), answer.AllowedHosts);
        return answer.Results.Select((r, i) => ResultUnfaithful(r, judged[i], i)).FirstOrDefault(at => at is not null)
            ?? (answer.SearchSuggestions is { Length: > SearchWebResponse.MaxSuggestionsLength } ? "$.searchSuggestions" : null);
    }

    private static string? ResultUnfaithful(SearchWebResult r, FoundResult judged, int i)
    {
        var at = $"$.results[{i.ToString(System.Globalization.CultureInfo.InvariantCulture)}]";
        if (r.Rank != i + 1) return $"{at}.rank";
        if (r.Url is { } url && (string.IsNullOrWhiteSpace(url) || url.Length > SearchFilter.MaxUrlLength)) return $"{at}.url";
        if (r.Title is { } title && (string.IsNullOrWhiteSpace(title) || title.Length > SearchFilter.MaxTitleLength)) return $"{at}.title";
        if (r.Unresolved is { } why && (r.Url is not null || !Unresolvable(why))) return $"{at}.unresolved";
        // Kept by that rule, its page not submitted: the platform's to say, never the rule's.
        if (r.Outcome == SearchResultOutcome.NotSubmitted) judged = judged.Outcome == SearchResultOutcome.Kept ? judged with { Outcome = r.Outcome, PageId = null } : judged;
        return r.Outcome != judged.Outcome ? $"{at}.outcome" : r.PageId != judged.PageId ? $"{at}.pageId" : null;
    }

    private static bool Unresolvable(string why) =>
        why is PageProblems.UrlNotAllowed or PageProblems.Unreachable or PageProblems.TooManyRedirects
        || (why.Length == "HTTP_STATUS:".Length + 3 && why.StartsWith("HTTP_STATUS:", StringComparison.Ordinal) && why[^3..].All(char.IsAsciiDigit));
}

using System.Net;
using System.Text.Json;
using Aml.Contracts.Search;
using Aml.Core.PublicTextReading.Documents;
using Aml.Core.Search;
using Aml.Infra.Platform;

namespace Aml.Infra.Search.Platform;

public sealed class PlatformSearch(PlatformCall platform, string path, Action<int?, TimeSpan>? observe = null) : IGroundingSearch
{
    public const string SearchWeb = "searchWeb";

    public const string Contract = "v1/searches", Internal = "internal/searches";

    public string Provider => "platform";

    public async Task<GroundingAnswer> SearchAsync(string query, int count, CancellationToken ct)
    {
        using var message = PlatformCall.Request(HttpMethod.Post, path, JsonSerializer.Serialize(new SearchWebRequest(query, count), PlatformJson.Outbound));
        var answer = await platform.AskAsync<SearchWebResponse>(message, Operation, observe, ct).ConfigureAwait(false);
        if (Unfaithful(answer, count) is { } at) throw PlatformAnswer.Refused(SearchWeb, at);
        return new GroundingAnswer(answer.Results, answer.AllowedHosts, answer.SearchSuggestions);
    }

    private static readonly PlatformOperation Operation = new(SearchWeb, Refusal);

    private static Exception? Refusal(HttpResponseMessage response, string? code) => (response.StatusCode, code) switch
    {
        (HttpStatusCode.TooManyRequests, WebSearchCodes.QuotaSpent) =>
            new WebSearchQuotaSpentException("The quota of the platform's search provider is spent (429).", response.Headers.RetryAfter?.Delta),
        (HttpStatusCode.FailedDependency, _) => new WebSearchProviderFaultException("The platform's search provider refused the platform's request (424)."),
        (HttpStatusCode.UnprocessableEntity, _) => new WebSearchRejectedException("The platform's search provider refused the query (422)."),
        (HttpStatusCode.ServiceUnavailable, WebSearchCodes.Unavailable) => new WebSearchUnavailableException("The platform's search provider could not answer now (503)."),
        _ => null,
    };

    private static string? Unfaithful(SearchWebResponse answer, int count)
    {
        if (answer.Results.Count > count) return "$.results";
        if (answer.AllowedHosts.Any(h => PageHosts.Entry(h) != h)) return "$.allowedHosts";
        var judged = SearchFilter.Judge(answer.Results.Select(r => new WebSearchResult(r.Rank, r.Url, r.Title, r.Unresolved)), answer.AllowedHosts);
        return answer.Results.Select((r, i) => ResultUnfaithful(r, judged[i], i)).FirstOrDefault(at => at is not null)
            ?? (answer.SearchSuggestions is { Length: > SearchWebResponse.MaxSuggestionsLength } ? "$.searchSuggestions" : null);
    }

    private static string? ResultUnfaithful(FoundResult r, FoundResult judged, int i)
    {
        var at = $"$.results[{PlatformAnswer.N(i)}]";
        if (r.Rank != i + 1) return $"{at}.rank";
        if (r.Url is { } url && (string.IsNullOrWhiteSpace(url) || url.Length > SearchFilter.MaxUrlLength)) return $"{at}.url";
        if (r.Title is { } title && (string.IsNullOrWhiteSpace(title) || title.Length > SearchFilter.MaxTitleLength)) return $"{at}.title";
        if (r.Unresolved is { } why && (r.Url is not null || !Unresolvable(why))) return $"{at}.unresolved";
        if (r.Outcome == SearchResultOutcome.NotSubmitted) judged = judged.Outcome == SearchResultOutcome.Allowed ? judged with { Outcome = r.Outcome, DocumentId = null } : judged;
        if (r.Outcome != judged.Outcome) return $"{at}.outcome";
        return r.DocumentId != judged.DocumentId ? $"{at}.documentId" : null;
    }

    private static bool Unresolvable(string why) =>
        why is DocumentProblems.UrlNotAllowed or DocumentProblems.Unreachable or DocumentProblems.TooManyRedirects
        || (why.Length == "HTTP_STATUS:".Length + 3 && why.StartsWith("HTTP_STATUS:", StringComparison.Ordinal) && why[^3..].All(char.IsAsciiDigit));
}

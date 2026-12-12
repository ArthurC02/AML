using System.Net;
using System.Text.Json;
using Aml.Contracts.Search;
using Aml.Core.PublicTextReading.Pages;
using Aml.Core.Search;
using Aml.Infra.Platform;

namespace Aml.Infra.Search.Platform;

/// <summary>The bank's client of the platform's <c>searchWeb</c> (platform-contract.md#operations): nothing of the Case leaves
/// but the query string. The platform's 424 is <see cref="WebSearchProviderFaultException"/>, dead-lettered as in the
/// one-application mode.</summary>
public sealed class PlatformWebSearch(HttpClient http, TimeSpan timeout, TimeProvider clock, Action<int?, TimeSpan>? observe = null) : IWebSearch
{
    public const string SearchWeb = "searchWeb";

    private const string Path = "v1/searches";

    /// <summary>Which provider the platform asked is the platform's setting.</summary>
    public string Provider => "platform";

    public async Task<WebSearchAnswer> SearchAsync(string query, int count, CancellationToken ct)
    {
        IWebSearch.Require(query, count);
        using var message = PlatformCall.Request(HttpMethod.Post, Path, JsonSerializer.Serialize(new SearchWebRequest(query, count), PlatformJson.Outbound));
        var (status, answer) = await PlatformCall.SendAsync(http, message, timeout, clock, observe, ct, bodilessAnswer: HttpStatusCode.FailedDependency).ConfigureAwait(false);
        if (status == HttpStatusCode.FailedDependency) throw new WebSearchProviderFaultException("The platform's search provider refused the platform's request (424).");
        using var document = answer!;
        if (status != HttpStatusCode.OK) throw new InvalidDataException($"The platform answered searchWeb with {(int)status}; the contract answers 200.");
        return Answer(document, count);
    }

    private static WebSearchAnswer Answer(JsonDocument answer, int count)
    {
        PlatformAnswer.RequireSchemaVersion(answer.RootElement, SearchWebResponse.CurrentSchemaVersion);
        if (PlatformAnswer.Absent(answer.RootElement, typeof(SearchWebResponse)) is { } absent) throw new InvalidDataException($"The platform's search answer lacks a valid {absent}.");
        var read = PlatformAnswer.Read<SearchWebResponse>(answer, SearchWeb) ?? throw new InvalidDataException("The platform's search answer lacks a valid $.");
        if ((PlatformAnswer.Invalid(read) ?? Unfaithful(read, count)) is { } at) throw new InvalidDataException($"The platform's search answer holds no valid value at {at}.");
        return new WebSearchAnswer([.. read.Results.Select(r => new WebSearchResult(r.Rank, r.Url, r.Title, null, r.Unresolved))], read.SearchSuggestions);
    }

    // The path of the first value the provider cannot have given (external-sources.md#grounding-search-source-3).
    private static string? Unfaithful(SearchWebResponse answer, int count)
    {
        if (answer.Results.Count > count) return "$.results";
        return answer.Results.Select(ResultUnfaithful).FirstOrDefault(at => at is not null)
            ?? (answer.SearchSuggestions is { Length: > SearchWebResponse.MaxSuggestionsLength } ? "$.searchSuggestions" : null);
    }

    private static string? ResultUnfaithful(SearchWebResult r, int i)
    {
        var at = $"$.results[{i.ToString(System.Globalization.CultureInfo.InvariantCulture)}]";
        if (r.Rank != i + 1) return $"{at}.rank";
        if (r.Url is { } url && (string.IsNullOrWhiteSpace(url) || url.Length > SearchWebResponse.MaxUrlLength)) return $"{at}.url";
        if (r.Title is { } title && (string.IsNullOrWhiteSpace(title) || title.Length > SearchWebResponse.MaxTitleLength)) return $"{at}.title";
        return r.Unresolved is { } why && (r.Url is not null || !Unresolvable(why)) ? $"{at}.unresolved" : null;
    }

    private static bool Unresolvable(string why) =>
        why is PageProblems.UrlNotAllowed or PageProblems.Unreachable or PageProblems.TooManyRedirects
        || (why.Length == "HTTP_STATUS:".Length + 3 && why.StartsWith("HTTP_STATUS:", StringComparison.Ordinal) && why[^3..].All(char.IsAsciiDigit));
}

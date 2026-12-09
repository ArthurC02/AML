using System.Net;
using System.Text.Json;
using Aml.Core.Pages;
using Aml.Core.Shared;

namespace Aml.Infra.Platform;

/// <summary>The body of <c>POST /v1/searches</c> (<c>searchWeb</c>): one query string and how many results, nothing else.
/// The platform refuses a request outside these bounds; the bank's client never sends one.</summary>
public sealed record SearchWebRequest(string? Query, int? Count)
{
    /// <summary>The longest query the platform takes, the port's (<see cref="IWebSearch.MaxQueryLength"/>).</summary>
    public const int MaxQueryLength = IWebSearch.MaxQueryLength;

    /// <summary>The most results one request asks for, the port's (<see cref="IWebSearch.MaxCount"/>).</summary>
    public const int MaxCount = IWebSearch.MaxCount;
}

/// <summary>One result as the platform answers it: the provider's rank, the real URL (null when none was given or resolved),
/// the title, and why the provider's link gave no URL. No snippet: the bank neither keeps nor reads one.</summary>
public sealed record SearchWebResult(int Rank, string? Url = null, string? Title = null, string? Unresolved = null);

/// <summary>The answer of <c>searchWeb</c>: the results in rank order and the provider's search-suggestion block, HTML stored and
/// returned as data, never rendered by this system.</summary>
public sealed record SearchWebResponse(int SchemaVersion, IReadOnlyList<SearchWebResult> Results, string? SearchSuggestions = null)
{
    /// <summary>The shape this build writes and reads; any other is refused, not half-read.</summary>
    public const int CurrentSchemaVersion = 1;

    /// <summary>A URL is sent to one character over the longest page URL: a longer one breaks the page-URL rules either way,
    /// and the bank records it cut, as in the one-application mode.</summary>
    public const int MaxUrlLength = PageUrl.MaxLength + 1;

    /// <summary>A title is sent to at most 300 characters.</summary>
    public const int MaxTitleLength = 300;

    /// <summary>The search suggestions are sent whole, up to 2 MiB of characters.</summary>
    public const int MaxSuggestionsLength = 2 * 1024 * 1024;

    /// <summary>The provider's answer as the platform sends it: each URL and title cut to its length, no snippet.</summary>
    public static SearchWebResponse Of(WebSearchAnswer answer) => new(CurrentSchemaVersion,
        [.. answer.Results.Select(r => new SearchWebResult(r.Rank, r.Url is null ? null : TextCharacters.Head(r.Url, MaxUrlLength),
            r.Title is null ? null : TextCharacters.Head(r.Title, MaxTitleLength), r.Unresolved))], answer.SearchSuggestions);
}

/// <summary>
/// The bank side's client of the platform's <c>searchWeb</c> (platform-contract.md), the grounding search's provider in the
/// platform mode: one query string and the count in the body of <c>POST /v1/searches</c>, nothing else of the Case; the
/// request, the time limit (Platform:TimeoutSeconds) and the error mapping are <see cref="PlatformCall"/>'s: unavailable
/// (unreachable, past the time limit, 5xx, 408, 429, a success that is not JSON) is
/// <see cref="Aml.Core.Screening.PlatformUnavailableException"/>, retried by the job; the platform's 424 SEARCH_PROVIDER_FAULT is
/// <see cref="WebSearchProviderFaultException"/>, dead-lettered as in the one-application mode; any other refusal
/// <see cref="Aml.Core.Screening.PlatformRequestRejectedException"/>, dead-lettered. Every answer is checked before use
/// (<see cref="Answer"/>): a missing, unknown or out-of-bounds value refuses the whole answer.
/// </summary>
/// <param name="observe">Told the HTTP status (null with none) and the elapsed time of every call.</param>
public sealed class PlatformWebSearch(HttpClient http, TimeSpan timeout, TimeProvider clock, Action<int?, TimeSpan>? observe = null) : IWebSearch
{
    public const string SearchWeb = "searchWeb";

    private const string Path = "v1/searches";

    /// <summary>The run records that the platform searched; which provider it asked is the platform's setting.</summary>
    public string Provider => "platform";

    /// <exception cref="ArgumentException">Arguments the port refuses (<see cref="IWebSearch.Require"/>); nothing is sent.</exception>
    /// <exception cref="InvalidDataException">An answer that is not the contract's, or a status other than 200 and 424.</exception>
    public async Task<WebSearchAnswer> SearchAsync(string query, int count, CancellationToken ct)
    {
        IWebSearch.Require(query, count);
        using var message = PlatformCall.Request(HttpMethod.Post, Path, JsonSerializer.Serialize(new SearchWebRequest(query, count), PlatformCall.Outbound));
        var (status, answer) = await PlatformCall.SendAsync(http, message, timeout, clock, observe, ct, bodilessAnswer: HttpStatusCode.FailedDependency).ConfigureAwait(false);
        if (status == HttpStatusCode.FailedDependency) throw new WebSearchProviderFaultException("The platform's search provider refused the platform's request (424).");
        using var document = answer!;
        if (status != HttpStatusCode.OK) throw new InvalidDataException($"The platform answered searchWeb with {(int)status}; the contract answers 200.");
        return Answer(document, count);
    }

    /// <summary>
    /// The answer, checked before use: schemaVersion 1; every value the contract makes mandatory present (<see cref="PlatformCall.Absent"/>);
    /// read strictly (<see cref="PlatformCall.Wire"/>); no null entry (<see cref="PlatformCall.Invalid"/>); and <see cref="Unfaithful"/>.
    /// The snippet is none: the platform sends none.
    /// </summary>
    private static WebSearchAnswer Answer(JsonDocument answer, int count)
    {
        PlatformCall.RequireSchemaVersion(answer.RootElement, SearchWebResponse.CurrentSchemaVersion);
        if (PlatformCall.Absent(answer.RootElement, typeof(SearchWebResponse)) is { } absent) throw new InvalidDataException($"The platform's search answer lacks a valid {absent}.");
        var read = PlatformCall.Read<SearchWebResponse>(answer, SearchWeb) ?? throw new InvalidDataException("The platform's search answer lacks a valid $.");
        if ((PlatformCall.Invalid(read) ?? Unfaithful(read, count)) is { } at) throw new InvalidDataException($"The platform's search answer holds no valid value at {at}.");
        return new WebSearchAnswer([.. read.Results.Select(r => new WebSearchResult(r.Rank, r.Url, r.Title, null, r.Unresolved))], read.SearchSuggestions);
    }

    /// <summary>
    /// The path of the first value the provider cannot have given (external-sources.md#the-gemini-provider): more results than
    /// asked for; a rank other than its place (1, 2, …); a URL or title blank or over its length; an unresolved reason beside a
    /// URL, or other than URL_NOT_ALLOWED, UNREACHABLE, TOO_MANY_REDIRECTS or HTTP_STATUS:&lt;three digits&gt;; search suggestions
    /// over their length. Null when there is none.
    /// </summary>
    private static string? Unfaithful(SearchWebResponse answer, int count)
    {
        if (answer.Results.Count > count) return "$.results";
        for (var i = 0; i < answer.Results.Count; i++)
        {
            var r = answer.Results[i];
            var at = $"$.results[{i.ToString(System.Globalization.CultureInfo.InvariantCulture)}]";
            if (r.Rank != i + 1) return $"{at}.rank";
            if (r.Url is { } url && (string.IsNullOrWhiteSpace(url) || url.Length > SearchWebResponse.MaxUrlLength)) return $"{at}.url";
            if (r.Title is { } title && (string.IsNullOrWhiteSpace(title) || title.Length > SearchWebResponse.MaxTitleLength)) return $"{at}.title";
            if (r.Unresolved is { } why && (r.Url is not null || !Unresolvable(why))) return $"{at}.unresolved";
        }
        return answer.SearchSuggestions is { Length: > SearchWebResponse.MaxSuggestionsLength } ? "$.searchSuggestions" : null;
    }

    // The page problems a provider's redirect link resolution gives (external-sources.md#the-gemini-provider).
    private static bool Unresolvable(string why) =>
        why is PageProblems.UrlNotAllowed or PageProblems.Unreachable or PageProblems.TooManyRedirects
        || (why.Length == "HTTP_STATUS:".Length + 3 && why.StartsWith("HTTP_STATUS:", StringComparison.Ordinal) && why[^3..].All(char.IsAsciiDigit));
}

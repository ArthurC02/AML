using System.Diagnostics;
using System.Net;
using System.Text;
using System.Text.Json;
using Aml.Core.Pages;
using Aml.Infra.Web;

namespace Aml.Infra.Search;

/// <summary>Search:Gemini:* and Search:TimeoutSeconds as read (<see cref="GeminiWebSearch.Settings"/>). Its text never shows the key.</summary>
public sealed record GeminiSettings(string ApiKey, string Model, Uri BaseUrl, TimeSpan Timeout)
{
    public override string ToString() => $"GeminiSettings {{ Model = {Model}, BaseUrl = {BaseUrl}, Timeout = {Timeout} }}";
}

/// <summary>
/// The grounding search's provider (external-sources.md#grounding-search-source-3): Gemini's <c>generateContent</c> with the
/// Google Search tool, one request per query, the query the only content sent and the key in the <c>x-goog-api-key</c> header.
/// The answer text is not used: the results are the web sources of the answer's grounding metadata, in their order, each
/// redirect link resolved here to its real URL (every hop through the <see cref="UrlGuard"/>), so everything after this
/// class sees real URLs only. The search-suggestion block is returned with the results, to be shown with them.
/// </summary>
/// <param name="http">Sends the API call and the redirect hops; its own timeout is not used. In production its handler is
/// <see cref="Handler"/>.</param>
/// <param name="resolve">Host name to addresses for the guard (Dns.GetHostAddressesAsync; a table in tests).</param>
public sealed class GeminiWebSearch(HttpClient http, GeminiSettings settings, Func<string, CancellationToken, Task<IPAddress[]>> resolve, TimeProvider clock) : IWebSearch
{
    public const string HttpClientName = "aml-gemini";

    /// <summary>The documented API host, Search:Gemini:BaseUrl's default.</summary>
    public const string DefaultBaseUrl = "https://generativelanguage.googleapis.com/";

    /// <summary>The host of the grounding sources' redirect links, resolved before the results leave this class.</summary>
    public const string RedirectHost = "vertexaisearch.cloud.google.com";

    /// <summary>The largest answer read; a larger one is unavailable, not half-read.</summary>
    public const int MaxAnswerBytes = 2 * 1024 * 1024;

    /// <summary>The characters of a result's snippet (its cited text segments, joined).</summary>
    public const int MaxSnippetLength = 300;

    /// <summary>One call's time limit, the redirect links' resolution included, when Search:TimeoutSeconds is unset.</summary>
    public static readonly TimeSpan DefaultTimeout = TimeSpan.FromSeconds(10);

    /// <summary>The most of an error answer read for its error status.</summary>
    private const int MaxErrorBytes = 64 * 1024;

    private static readonly JsonSerializerOptions Outbound = new() { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    public string Provider => "gemini";

    /// <summary>
    /// The settings from Search:Provider and Search:Gemini:*, or null when no provider is set (empty counts as unset). Stops the
    /// start (throws, the key never in the message) on an unknown provider, a key set but empty or not a header value
    /// (<see cref="IsHeaderValue"/>: refused, never trimmed, also without a provider), a provider without a key or a model, a
    /// model name that is not one path segment of letters, digits, '.', '-' and '_', or a base URL that is not absolute https or
    /// holds user info, a query or a fragment (empty counts as unset: the default), or a time limit (Search:TimeoutSeconds,
    /// unset: <see cref="DefaultTimeout"/>) not above zero.
    /// </summary>
    public static GeminiSettings? Settings(string? provider, string? apiKey, string? model, string? baseUrl, TimeSpan? timeout = null)
    {
        if (apiKey is not null && string.IsNullOrWhiteSpace(apiKey)) throw new InvalidOperationException("Search:Gemini:ApiKey is set but empty.");
        if (apiKey is not null && !IsHeaderValue(apiKey)) throw new InvalidOperationException("Search:Gemini:ApiKey must be visible ASCII characters with no white space.");
        if (string.IsNullOrWhiteSpace(provider)) return null;
        if (!provider.Equals("gemini", StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("Search:Provider names an unknown provider; the one built is \"gemini\".");
        if (apiKey is null) throw new InvalidOperationException("Search:Provider is gemini but Search:Gemini:ApiKey is not set.");
        if (string.IsNullOrWhiteSpace(model)) throw new InvalidOperationException("Search:Provider is gemini but Search:Gemini:Model is not set.");
        if (!(char.IsAsciiLetterOrDigit(model[0]) && model.All(c => char.IsAsciiLetterOrDigit(c) || c is '.' or '-' or '_')))
            throw new InvalidOperationException("Search:Gemini:Model must be a model name of letters, digits, '.', '-' and '_'.");
        if (!Uri.TryCreate(string.IsNullOrEmpty(baseUrl) ? DefaultBaseUrl : baseUrl, UriKind.Absolute, out var root) || root.Scheme != Uri.UriSchemeHttps
            || root.UserInfo.Length > 0 || root.Query.Length > 0 || root.Fragment.Length > 0)
            throw new InvalidOperationException("Search:Gemini:BaseUrl must be an absolute https URL without user info, query or fragment.");
        // The operation's path is resolved under the root, so the root ends with '/'.
        if (!root.AbsolutePath.EndsWith('/')) root = new Uri(root.GetLeftPart(UriPartial.Path) + "/");
        if (timeout is { } t && t <= TimeSpan.Zero) throw new InvalidOperationException("Search:TimeoutSeconds must be above zero.");
        return new GeminiSettings(apiKey, model, root, timeout ?? DefaultTimeout);
    }

    /// <summary>The production handler: the URL guard's (no automatic redirect, no proxy, no cookie, every connect to public
    /// addresses only), and no header propagator, so no traceparent, tracestate or baggage leaves with a request.</summary>
    public static HttpMessageHandler Handler(Func<string, CancellationToken, Task<IPAddress[]>> resolve)
    {
        var handler = UrlGuard.Handler(resolve);
        handler.ActivityHeadersPropagator = DistributedContextPropagator.CreateNoOutputPropagator();
        return handler;
    }

    public async Task<WebSearchAnswer> SearchAsync(string query, int count, CancellationToken ct)
    {
        IWebSearch.Require(query, count);
        using var deadline = new CancellationTokenSource(settings.Timeout, clock);
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(ct, deadline.Token);
        try
        {
            using var answer = await GenerateAsync(query, linked.Token).ConfigureAwait(false);
            var (sources, suggestions) = Read(answer.RootElement, count);
            return new WebSearchAnswer(await ResultsAsync(sources, linked.Token).ConfigureAwait(false), suggestions);
        }
        // No inner exception is kept: a handler's message may name a header or quote what it read.
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            throw new WebSearchUnavailableException("Gemini did not answer within the timeout.");
        }
        catch (HttpRequestException e) when (!ct.IsCancellationRequested)
        {
            throw new WebSearchUnavailableException($"Gemini could not be reached ({e.HttpRequestError}).");
        }
    }

    // The sources as results, numbered in order, each with its link resolved: once a link, however many sources carry it.
    private async Task<List<WebSearchResult>> ResultsAsync(List<(string? Link, string? Title, string? Snippet)> sources, CancellationToken ct)
    {
        var resolved = new Dictionary<string, (string? Url, string? Unresolved)>(StringComparer.Ordinal);
        var results = new List<WebSearchResult>();
        foreach (var (link, title, snippet) in sources)
        {
            if (link is not null && !resolved.ContainsKey(link)) resolved[link] = await ResolveAsync(link, ct).ConfigureAwait(false);
            var (url, unresolved) = link is null ? (null, null) : resolved[link];
            results.Add(new WebSearchResult(results.Count + 1, url, title, snippet, unresolved));
        }
        return results;
    }

    /// <summary>Whether a key can be sent as a header value as it is: visible ASCII (0x21 to 0x7E) only, so no white space,
    /// control or non-ASCII character anywhere.</summary>
    public static bool IsHeaderValue(string value) => value.Length > 0 && value.All(c => c is > ' ' and < '\u007f');

    private async Task<JsonDocument> GenerateAsync(string query, CancellationToken ct)
    {
        var body = JsonSerializer.Serialize(new { contents = new[] { new { parts = new[] { new { text = query } } } }, tools = new[] { new { google_search = new { } } } }, Outbound);
        using var request = new HttpRequestMessage(HttpMethod.Post, new Uri(settings.BaseUrl, $"v1beta/models/{settings.Model}:generateContent"))
        {
            Content = new StringContent(body, Encoding.UTF8, "application/json"),
        };
        // Checked here too, so a key that reached the client another way never meets a header parser that would quote it.
        if (!IsHeaderValue(settings.ApiKey) || !request.Headers.TryAddWithoutValidation("x-goog-api-key", settings.ApiKey))
            throw new WebSearchProviderFaultException("Search:Gemini:ApiKey is not a valid header value.");
        request.Headers.Accept.ParseAdd("application/json");
        using var reply = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
        var status = (int)reply.StatusCode;
        if (status is 408 or 429 or >= 500) throw new WebSearchUnavailableException($"Gemini answered {status}.");
        if (status == 400)
        {
            // A 400 is the query's only when the provider says the argument is invalid and names no reason of this host's
            // (an invalid key is a 400 INVALID_ARGUMENT with API_KEY_INVALID); a precondition of this host (FAILED_PRECONDITION:
            // billing, region) or a host reason is this host's; any other 400, or one whose error cannot be read, is not known
            // to be either, so it is retried as unavailable, never blamed on the query or on the settings.
            var (error, reason) = await ErrorAsync(reply, ct).ConfigureAwait(false);
            if (reason is not null && HostReasons.Contains(reason)) throw new WebSearchProviderFaultException($"Gemini refused this host's request with 400 ({reason}).");
            if (error == "FAILED_PRECONDITION") throw new WebSearchProviderFaultException("Gemini refused this host's request with 400 (FAILED_PRECONDITION).");
            if (error == "INVALID_ARGUMENT") throw new WebSearchRejectedException("Gemini refused the query with 400.");
            throw new WebSearchUnavailableException($"Gemini answered 400 with an error it could not classify ({error ?? "none readable"}).");
        }
        // Every other refusal (401, 403, 404, another 4xx, a 3xx) is about this host's key, model or project.
        if (!reply.IsSuccessStatusCode) throw new WebSearchProviderFaultException($"Gemini refused this host's request with {status}.");
        byte[]? bytes;
        try
        {
            bytes = reply.Content.Headers.ContentLength > MaxAnswerBytes ? null : await PoliteFetcher.ReadAtMost(reply, MaxAnswerBytes, ct).ConfigureAwait(false);
        }
        catch (IOException)
        {
            throw new WebSearchUnavailableException("Gemini's answer was cut off.");
        }
        if (bytes is null) throw new WebSearchUnavailableException($"Gemini's answer is over {MaxAnswerBytes} bytes.");
        try
        {
            return JsonDocument.Parse(bytes);
        }
        catch (JsonException)
        {
            // The parser's message quotes the answer: neither it nor the exception is passed on.
            throw new WebSearchUnavailableException("Gemini's answer is not JSON.");
        }
    }

    // The web sources of the first candidate's grounding metadata, in order, at most count; each with its link, title and the
    // text segments citing it. A blocked query is refused; no candidate, or one without any web source that ended otherwise
    // than STOP or MAX_TOKENS, is unavailable; one without a web source that ended normally has none (zero results). Every
    // value is read only after its kind is checked (Field), so an answer of another shape is unavailable, never another exception.
    private static (List<(string? Link, string? Title, string? Snippet)> Sources, string? Suggestions) Read(JsonElement root, int count)
    {
        if (root.ValueKind != JsonValueKind.Object) throw Malformed();
        if (Field(Field(root, "promptFeedback", JsonValueKind.Object), "blockReason", JsonValueKind.String) is { } reason)
            throw new WebSearchRejectedException($"Gemini blocked the query ({Code(reason.GetString())}).");
        if (Field(root, "candidates", JsonValueKind.Array) is not { } candidates || candidates.GetArrayLength() == 0)
            throw new WebSearchUnavailableException("Gemini answered no candidate.");
        var candidate = candidates[0];
        if (candidate.ValueKind != JsonValueKind.Object) throw Malformed();
        var finish = Field(candidate, "finishReason", JsonValueKind.String)?.GetString();
        var metadata = Field(candidate, "groundingMetadata", JsonValueKind.Object);
        var suggestions = Field(Field(metadata, "searchEntryPoint", JsonValueKind.Object), "renderedContent", JsonValueKind.String)?.GetString();

        // The web chunks by their index among all chunks (the index the supports cite).
        var webChunks = new List<(int Index, JsonElement Web)>();
        var n = 0;
        foreach (var chunk in Items(Field(metadata, "groundingChunks", JsonValueKind.Array)))
        {
            var i = n++;
            if (chunk.ValueKind != JsonValueKind.Object) throw Malformed();
            // A source that is not a web page (an image, a map place) is no result.
            if (Field(chunk, "web", JsonValueKind.Object) is { } web) webChunks.Add((i, web));
        }
        if (webChunks.Count == 0)
            return finish is null or "STOP" or "MAX_TOKENS" ? ([], suggestions) : throw new WebSearchUnavailableException($"Gemini's answer ended {Code(finish)} without sources.");

        var cited = new Dictionary<int, List<string>>();
        foreach (var support in Items(Field(metadata, "groundingSupports", JsonValueKind.Array))) Cite(support, cited);

        var sources = new List<(string?, string?, string?)>();
        foreach (var (i, web) in webChunks.Take(count)) // count 0 or below: none
            sources.Add((Text(Field(web, "uri", JsonValueKind.String)), Text(Field(web, "title", JsonValueKind.String)),
                cited.TryGetValue(i, out var texts) ? Aml.Core.Shared.TextCharacters.Head(string.Join(" ", texts), MaxSnippetLength) : null));
        return (sources, suggestions);
    }

    // A grounding support: its segment's text cited for each chunk index it names, once a chunk.
    private static void Cite(JsonElement support, Dictionary<int, List<string>> cited)
    {
        if (support.ValueKind != JsonValueKind.Object) throw Malformed();
        var text = Field(Field(support, "segment", JsonValueKind.Object), "text", JsonValueKind.String)?.GetString();
        foreach (var index in Items(Field(support, "groundingChunkIndices", JsonValueKind.Array)))
        {
            // An index must be a whole number; one that names no chunk cites nothing.
            if (index.ValueKind != JsonValueKind.Number || !index.TryGetInt32(out var i)) throw Malformed();
            if (text is not { Length: > 0 }) continue;
            if (!cited.TryGetValue(i, out var texts)) cited[i] = texts = [];
            if (!texts.Contains(text)) texts.Add(text);
        }
    }

    // The link's real URL: a link off the redirect host is itself; one on it is asked, without following, for its Location,
    // hop by hop, at most PoliteFetcher.MaxRedirects requests, each through the guard, and the URL reached is guarded too.
    // Otherwise null and why (a page problem code). Only the overall deadline ends it early, as the whole call.
    private async Task<(string? Url, string? Unresolved)> ResolveAsync(string link, CancellationToken ct)
    {
        if (!Uri.TryCreate(link, UriKind.Absolute, out var url)) return (null, PageProblems.UrlNotAllowed);
        for (var hop = 0; ; hop++)
        {
            if (await UrlGuard.RefusalAsync(url, resolve, ct).ConfigureAwait(false) is { } refused) return (null, refused);
            if (!url.Host.Equals(RedirectHost, StringComparison.OrdinalIgnoreCase)) return (url.AbsoluteUri, null);
            if (hop == PoliteFetcher.MaxRedirects) return (null, PageProblems.TooManyRedirects);
            var (next, problem) = await RedirectAsync(url, ct).ConfigureAwait(false);
            if (next is null) return (null, problem);
            url = next;
        }
    }

    // One request on the redirect host, not followed: the URL its Location names, else null and why.
    private async Task<(Uri? Next, string? Problem)> RedirectAsync(Uri url, CancellationToken ct)
    {
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, url) { Version = HttpVersion.Version11 };
            using var reply = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
            var status = (int)reply.StatusCode;
            if (status is not (>= 300 and < 400) || reply.Headers.Location is not { } location) return (null, PageProblems.HttpStatus(status));
            return (new Uri(url, location), null);
        }
        catch (HttpRequestException e) when (e.InnerException is AddressRefusedException)
        {
            return (null, PageProblems.UrlNotAllowed);
        }
        catch (Exception e) when (e is HttpRequestException or IOException && !ct.IsCancellationRequested)
        {
            return (null, PageProblems.Unreachable);
        }
    }

    // A property of the kind expected, null when absent or JSON null; another kind is an answer not of Gemini's shape.
    private static JsonElement? Field(JsonElement? parent, string name, JsonValueKind kind) =>
        parent is not { } p || !p.TryGetProperty(name, out var value) || value.ValueKind == JsonValueKind.Null ? null
        : value.ValueKind == kind ? value : throw Malformed();

    private static IEnumerable<JsonElement> Items(JsonElement? array) => array?.EnumerateArray() ?? Enumerable.Empty<JsonElement>();

    // A provider's text as a result carries it: trimmed, and absent when nothing is left, so no cut of it is ever blank.
    private static string? Text(JsonElement? value) => value?.GetString()?.Trim() is { Length: > 0 } s ? s : null;

    // An enum-like value of the answer, kept to letters, digits and '_' so a message never carries free text.
    private static string Code(string? value) => value is { Length: > 0 and <= 40 } && value.All(c => char.IsAsciiLetterOrDigit(c) || c == '_') ? value : "?";

    /// <summary>The reasons of a google.rpc.ErrorInfo in the googleapis.com domain (google/api/error_reason.proto,
    /// googleapis/googleapis, read 2026-12-09): each is about the caller's key, credentials, project, billing, quota or
    /// policy, none about the request's content. ERROR_REASON_UNSPECIFIED is left out.</summary>
    private static readonly HashSet<string> HostReasons = new(StringComparer.Ordinal)
    {
        "SERVICE_DISABLED", "BILLING_DISABLED", "API_KEY_INVALID", "API_KEY_SERVICE_BLOCKED", "RATE_LIMIT_EXCEEDED",
        "RESOURCE_QUOTA_EXCEEDED", "API_KEY_HTTP_REFERRER_BLOCKED", "API_KEY_IP_ADDRESS_BLOCKED", "API_KEY_ANDROID_APP_BLOCKED",
        "LOCATION_TAX_POLICY_VIOLATED", "USER_PROJECT_DENIED", "CONSUMER_SUSPENDED", "API_KEY_IOS_APP_BLOCKED", "CONSUMER_INVALID",
        "SECURITY_POLICY_VIOLATED", "ACCESS_TOKEN_EXPIRED", "ACCESS_TOKEN_SCOPE_INSUFFICIENT", "ACCOUNT_STATE_INVALID",
        "ACCESS_TOKEN_TYPE_UNSUPPORTED", "CREDENTIALS_MISSING", "RESOURCE_PROJECT_INVALID", "SESSION_COOKIE_INVALID",
        "USER_BLOCKED_BY_ADMIN", "RESOURCE_USAGE_RESTRICTION_VIOLATED", "SYSTEM_PARAMETER_UNSUPPORTED", "ORG_RESTRICTION_VIOLATION",
        "ORG_RESTRICTION_HEADER_INVALID", "SERVICE_NOT_VISIBLE", "GCP_SUSPENDED", "LOCATION_POLICY_VIOLATED", "MISSING_ORIGIN",
        "OVERLOADED_CREDENTIALS", "LOCATION_ORG_POLICY_VIOLATED", "TLS_ORG_POLICY_VIOLATED", "EMULATOR_QUOTA_EXCEEDED",
        "CREDENTIAL_ANDROID_APP_INVALID", "IAM_PERMISSION_DENIED", "JWT_TOKEN_INVALID", "CREDENTIAL_TYPE_UNSUPPORTED",
        "ACCOUNT_TYPE_UNSUPPORTED", "ENDPOINT_USAGE_RESTRICTION_VIOLATED", "TLS_CIPHER_RESTRICTION_VIOLATED", "MCP_SERVER_DISABLED",
    };

    // The error answer's error.status (INVALID_ARGUMENT, FAILED_PRECONDITION …) and the reason of its first ErrorInfo detail
    // in the googleapis.com domain, each kept to a code; null where there is none or the body cannot be read (over its cap,
    // not JSON, cut off). Only a bounded head of the body is read, and nothing of it but the codes is passed on.
    private static async Task<(string? Status, string? Reason)> ErrorAsync(HttpResponseMessage reply, CancellationToken ct)
    {
        try
        {
            if (await PoliteFetcher.ReadAtMost(reply, MaxErrorBytes, ct).ConfigureAwait(false) is not { } bytes) return (null, null);
            using var document = JsonDocument.Parse(bytes);
            if (document.RootElement.ValueKind != JsonValueKind.Object || !document.RootElement.TryGetProperty("error", out var e) || e.ValueKind != JsonValueKind.Object)
                return (null, null);
            var status = e.TryGetProperty("status", out var s) && s.ValueKind == JsonValueKind.String ? Code(s.GetString()) : null;
            var reason = e.TryGetProperty("details", out var details) && details.ValueKind == JsonValueKind.Array
                ? details.EnumerateArray().Where(d => d.ValueKind == JsonValueKind.Object
                        && d.TryGetProperty("@type", out var t) && t.ValueKind == JsonValueKind.String && t.GetString() == "type.googleapis.com/google.rpc.ErrorInfo"
                        && d.TryGetProperty("domain", out var dm) && dm.ValueKind == JsonValueKind.String && dm.GetString() == "googleapis.com"
                        && d.TryGetProperty("reason", out var r) && r.ValueKind == JsonValueKind.String)
                    .Select(d => Code(d.GetProperty("reason").GetString())).FirstOrDefault()
                : null;
            return (status, reason);
        }
        catch (Exception e) when (e is JsonException or IOException or HttpRequestException)
        {
            return (null, null);
        }
    }

    private static WebSearchUnavailableException Malformed() => new("Gemini's answer is not of its documented shape.");
}

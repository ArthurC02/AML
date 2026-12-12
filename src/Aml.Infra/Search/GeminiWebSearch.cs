using System.Diagnostics;
using System.Net;
using System.Text;
using System.Text.Json;
using Aml.Core.PublicTextReading.Pages;
using Aml.Core.Search;
using Aml.Infra.PublicTextReading.Web;

namespace Aml.Infra.Search;

/// <summary>Its text never shows the key.</summary>
public sealed record GeminiSettings(string ApiKey, string Model, Uri BaseUrl, TimeSpan Timeout)
{
    public override string ToString() => $"GeminiSettings {{ Model = {Model}, BaseUrl = {BaseUrl}, Timeout = {Timeout} }}";
}

/// <summary>The grounding search's provider (external-sources.md#the-gemini-provider). Each redirect link is resolved here,
/// every hop through the <see cref="UrlGuard"/>, so everything after this class sees real URLs only.</summary>
public sealed class GeminiWebSearch(HttpClient http, GeminiSettings settings, Func<string, CancellationToken, Task<IPAddress[]>> resolve, TimeProvider clock) : IWebSearch
{
    public const string HttpClientName = "aml-gemini";

    public const string DefaultBaseUrl = "https://generativelanguage.googleapis.com/";

    public const string RedirectHost = "vertexaisearch.cloud.google.com";

    /// <summary>A larger answer is unavailable, not half-read.</summary>
    public const int MaxAnswerBytes = 2 * 1024 * 1024;

    public const int MaxSnippetLength = 300;

    /// <summary>The redirect links' resolution included.</summary>
    public static readonly TimeSpan DefaultTimeout = TimeSpan.FromSeconds(10);

    private const int MaxErrorBytes = 64 * 1024;

    private static readonly JsonSerializerOptions Outbound = new() { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    public string Provider => "gemini";

    /// <summary>Null when no provider is set. A bad setting stops the start, the key never in the message; a key is refused,
    /// never trimmed, even without a provider.</summary>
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

    /// <summary>The URL guard's, and no trace context or baggage leaves with a request.</summary>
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

    // Each link resolved once, however many sources carry it.
    private async Task<List<WebSearchResult>> ResultsAsync(List<(string? Link, string? Title, string? Snippet)> sources, CancellationToken ct)
    {
        var resolved = new Dictionary<string, (string? Url, string? Unresolved)>(StringComparer.Ordinal);
        foreach (var link in sources.Select(s => s.Link).OfType<string>().Distinct(StringComparer.Ordinal))
            resolved[link] = await ResolveAsync(link, ct).ConfigureAwait(false);
        return [.. sources.Select((s, i) => s.Link is { } link
            ? new WebSearchResult(i + 1, resolved[link].Url, s.Title, s.Snippet, resolved[link].Unresolved)
            : new WebSearchResult(i + 1, null, s.Title, s.Snippet, null))];
    }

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
        if (status == 400) throw await BadRequestAsync(reply, ct).ConfigureAwait(false);
        // Every other refusal (401, 403, 404, another 4xx, a 3xx) is about this host's key, model or project.
        if (!reply.IsSuccessStatusCode) throw new WebSearchProviderFaultException($"Gemini refused this host's request with {status}.");
        return Parsed(await AnswerAsync(reply, ct).ConfigureAwait(false));
    }

    // The query's only for INVALID_ARGUMENT without a host reason (an invalid key is INVALID_ARGUMENT with
    // API_KEY_INVALID); a 400 not known to be either is retried, never blamed on the query or the settings.
    private static async Task<Exception> BadRequestAsync(HttpResponseMessage reply, CancellationToken ct)
    {
        var (error, reason) = await ErrorAsync(reply, ct).ConfigureAwait(false);
        if (reason is not null && HostReasons.Contains(reason)) return new WebSearchProviderFaultException($"Gemini refused this host's request with 400 ({reason}).");
        if (error == "FAILED_PRECONDITION") return new WebSearchProviderFaultException("Gemini refused this host's request with 400 (FAILED_PRECONDITION).");
        if (error == "INVALID_ARGUMENT") return new WebSearchRejectedException("Gemini refused the query with 400.");
        return new WebSearchUnavailableException($"Gemini answered 400 with an error it could not classify ({error ?? "none readable"}).");
    }

    private static async Task<byte[]> AnswerAsync(HttpResponseMessage reply, CancellationToken ct)
    {
        byte[]? bytes;
        try
        {
            bytes = reply.Content.Headers.ContentLength > MaxAnswerBytes ? null : await PoliteFetcher.ReadAtMost(reply, MaxAnswerBytes, ct).ConfigureAwait(false);
        }
        catch (IOException)
        {
            throw new WebSearchUnavailableException("Gemini's answer was cut off.");
        }
        return bytes ?? throw new WebSearchUnavailableException($"Gemini's answer is over {MaxAnswerBytes} bytes.");
    }

    private static JsonDocument Parsed(byte[] bytes)
    {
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

    // Every value is read only after its kind is checked (Field), so an answer of another shape is unavailable, never
    // another exception.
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
        var webChunks = WebChunks(metadata);
        if (webChunks.Count == 0)
            return finish is null or "STOP" or "MAX_TOKENS" ? ([], suggestions) : throw new WebSearchUnavailableException($"Gemini's answer ended {Code(finish)} without sources.");
        var cited = new Dictionary<int, List<string>>();
        foreach (var support in Items(Field(metadata, "groundingSupports", JsonValueKind.Array))) Cite(support, cited);
        // count 0 or below: none
        return ([.. webChunks.Take(count).Select(c => Source(c.Web, cited.GetValueOrDefault(c.Index)))], suggestions);
    }

    // By their index among all chunks: the index the supports cite. A source that is not a web page (an image, a map place)
    // is no result.
    private static List<(int Index, JsonElement Web)> WebChunks(JsonElement? metadata) =>
        [.. Items(Field(metadata, "groundingChunks", JsonValueKind.Array)).Select((chunk, i) => (Index: i, Web: Web(chunk)))
            .Where(c => c.Web is not null).Select(c => (c.Index, c.Web!.Value))];

    private static JsonElement? Web(JsonElement chunk) => chunk.ValueKind == JsonValueKind.Object ? Field(chunk, "web", JsonValueKind.Object) : throw Malformed();

    private static (string? Link, string? Title, string? Snippet) Source(JsonElement web, List<string>? texts) =>
        (Text(Field(web, "uri", JsonValueKind.String)), Text(Field(web, "title", JsonValueKind.String)),
            texts is null ? null : Aml.Core.SharedKernel.TextCharacters.Head(string.Join(" ", texts), MaxSnippetLength));

    private static void Cite(JsonElement support, Dictionary<int, List<string>> cited)
    {
        if (support.ValueKind != JsonValueKind.Object) throw Malformed();
        var text = Field(Field(support, "segment", JsonValueKind.Object), "text", JsonValueKind.String)?.GetString();
        foreach (var chunk in Items(Field(support, "groundingChunkIndices", JsonValueKind.Array)).Select(ChunkIndex)) Cite(cited, chunk, text);
    }

    // An index must be a whole number; one that names no chunk cites nothing.
    private static int ChunkIndex(JsonElement index) =>
        index.ValueKind == JsonValueKind.Number && index.TryGetInt32(out var i) ? i : throw Malformed();

    private static void Cite(Dictionary<int, List<string>> cited, int chunk, string? text)
    {
        if (text is not { Length: > 0 }) return;
        if (!cited.TryGetValue(chunk, out var texts)) cited[chunk] = texts = [];
        if (!texts.Contains(text)) texts.Add(text);
    }

    // Hop by hop, each through the guard, and the URL reached is guarded too.
    private async Task<(string? Url, string? Unresolved)> ResolveAsync(string link, CancellationToken ct)
    {
        if (!Uri.TryCreate(link, UriKind.Absolute, out var url)) return (null, PageProblems.UrlNotAllowed);
        (Uri? Next, string? Url, string? Unresolved) hop = (url, null, null);
        for (var n = 0; hop.Next is { } next; n++) hop = await HopAsync(next, n, ct).ConfigureAwait(false);
        return (hop.Url, hop.Unresolved);
    }

    // The next URL to follow, or none and where the link ended.
    private async Task<(Uri? Next, string? Url, string? Unresolved)> HopAsync(Uri url, int hop, CancellationToken ct)
    {
        if (await UrlGuard.RefusalAsync(url, resolve, ct).ConfigureAwait(false) is { } refused) return (null, null, refused);
        if (!url.Host.Equals(RedirectHost, StringComparison.OrdinalIgnoreCase)) return (null, url.AbsoluteUri, null);
        if (hop == PoliteFetcher.MaxRedirects) return (null, null, PageProblems.TooManyRedirects);
        var (next, problem) = await RedirectAsync(url, ct).ConfigureAwait(false);
        return (next, null, next is null ? problem : null);
    }

    private async Task<(Uri? Next, string? Problem)> RedirectAsync(Uri url, CancellationToken ct)
    {
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, url) { Version = HttpVersion.Version11 };
            using var reply = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
            var status = (int)reply.StatusCode;
            return status is not (>= 300 and < 400) || reply.Headers.Location is not { } location ? (null, PageProblems.HttpStatus(status)) : (new Uri(url, location), null);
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

    private static JsonElement? Field(JsonElement? parent, string name, JsonValueKind kind) =>
        parent is not { } p || !p.TryGetProperty(name, out var value) || value.ValueKind == JsonValueKind.Null ? null
        : value.ValueKind == kind ? value : throw Malformed();

    private static IEnumerable<JsonElement> Items(JsonElement? array) => array?.EnumerateArray() ?? Enumerable.Empty<JsonElement>();

    // Absent when nothing is left, so no cut of it is ever blank.
    private static string? Text(JsonElement? value) => value?.GetString()?.Trim() is { Length: > 0 } s ? s : null;

    // So a message never carries free text.
    private static string Code(string? value) => value is { Length: > 0 and <= 40 } && value.All(c => char.IsAsciiLetterOrDigit(c) || c == '_') ? value : "?";

    // google/api/error_reason.proto (googleapis/googleapis): each about the caller, none about the request's content.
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

    // Nothing of the body but the codes is passed on.
    private static async Task<(string? Status, string? Reason)> ErrorAsync(HttpResponseMessage reply, CancellationToken ct)
    {
        try
        {
            var bytes = await PoliteFetcher.ReadAtMost(reply, MaxErrorBytes, ct).ConfigureAwait(false);
            return bytes is null ? (null, null) : ErrorCodes(bytes);
        }
        catch (Exception e) when (e is JsonException or IOException or HttpRequestException)
        {
            return (null, null);
        }
    }

    private static (string? Status, string? Reason) ErrorCodes(byte[] bytes)
    {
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

    private static WebSearchUnavailableException Malformed() => new("Gemini's answer is not of its documented shape.");
}

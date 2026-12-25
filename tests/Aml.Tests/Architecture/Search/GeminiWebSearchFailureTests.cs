using System.Net;
using System.Text;
using System.Text.Json.Nodes;
using Aml.Core.Search;
using Aml.Infra.GoogleCloud;
using Aml.Infra.Search.Gemini;

namespace Aml.Tests.Architecture.Search;

/// <summary>
/// The Gemini provider's failures (external-sources.md#the-gemini-provider): each one retried or dead-lettered, its time limit,
/// and the caller's cancellation. Every answer is invented and served by a fake handler; nothing reaches Google.
/// </summary>
[Architecture(typeof(GeminiWebSearch))]
public class GeminiWebSearchFailureTests
{
    private const string Key = "KEY-SECRET-4711";
    private const string Query = "\"王大明\" (詐欺 OR 洗錢)";
    private const string Redirect = "https://vertexaisearch.cloud.google.com/grounding-api-redirect/";
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(10);
    private static readonly GeminiSettings Settings = new(Key, "test-model", new Uri("https://gemini.example.test/"), Timeout);

    /// <summary>One request as sent: method, URL, headers and body.</summary>
    private sealed record Sent(string Method, string Url, IReadOnlyList<string> Headers, string Body);

    /// <summary>Answers the API call with <paramref name="api"/> and each other URL with <paramref name="web"/>, recording every request.</summary>
    private sealed class Fake(Func<HttpResponseMessage> api, Func<Uri, CancellationToken, Task<HttpResponseMessage>>? web = null) : HttpMessageHandler
    {
        public System.Collections.Concurrent.ConcurrentQueue<Sent> Requests { get; } = new();

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var headers = request.Headers.Concat(request.Content?.Headers ?? Enumerable.Empty<KeyValuePair<string, IEnumerable<string>>>())
                .Select(h => $"{h.Key}: {string.Join(",", h.Value)}").ToList();
            var body = request.Content is null ? "" : await request.Content.ReadAsStringAsync(cancellationToken);
            Requests.Enqueue(new(request.Method.Method, request.RequestUri!.AbsoluteUri, headers, body));
            return request.RequestUri.Host == "gemini.example.test" ? api()
                : web is null ? new HttpResponseMessage(HttpStatusCode.NotFound) : await web(request.RequestUri, cancellationToken);
        }
    }

    private static HttpResponseMessage Json(string json, HttpStatusCode status = HttpStatusCode.OK) =>
        new(status) { Content = new StringContent(json, Encoding.UTF8, "application/json") };

    private static HttpResponseMessage Moved(string location) => new(HttpStatusCode.Found) { Headers = { Location = new Uri(location, UriKind.RelativeOrAbsolute) } };

    private static GeminiWebSearch Search(Fake fake, TimeProvider? clock = null, IReadOnlyDictionary<string, string[]>? dns = null) =>
        new(new HttpClient(fake), Settings, WebStub.Dns(dns), clock ?? TimeProvider.System);

    // A candidate with these web sources (uri, title; null leaves the field out) and grounding supports (text, chunk indices).
    private static string Answer(IEnumerable<(string? Uri, string? Title)> chunks, IEnumerable<(string Text, int[] Chunks)>? supports = null, string finish = "STOP") =>
        new JsonObject
        {
            ["candidates"] = new JsonArray(new JsonObject
            {
                ["content"] = new JsonObject { ["parts"] = new JsonArray(new JsonObject { ["text"] = "生成的回答，不使用。" }) },
                ["finishReason"] = finish,
                ["groundingMetadata"] = new JsonObject
                {
                    ["webSearchQueries"] = new JsonArray("王大明 詐欺"),
                    ["searchEntryPoint"] = new JsonObject { ["renderedContent"] = "<div>suggestions</div>" },
                    ["groundingChunks"] = new JsonArray([.. chunks.Select(c => (JsonNode)new JsonObject { ["web"] = Web(c) })]),
                    ["groundingSupports"] = new JsonArray([.. (supports ?? []).Select(s => (JsonNode)new JsonObject
                    {
                        ["segment"] = new JsonObject { ["startIndex"] = 0, ["endIndex"] = s.Text.Length, ["text"] = s.Text },
                        ["groundingChunkIndices"] = new JsonArray([.. s.Chunks.Select(i => (JsonNode)i)]),
                    })]),
                },
            }),
        }.ToJsonString();

    private static JsonObject Web((string? Uri, string? Title) c)
    {
        var web = new JsonObject();
        if (c.Uri is not null) web["uri"] = c.Uri;
        if (c.Title is not null) web["title"] = c.Title;
        return web;
    }

    // The overall timeout covers the resolution: a hop still waiting when it passes fails the whole call, retried.
    [Fact]
    public async Task A_timeout_while_resolving_fails_the_whole_call_as_unavailable()
    {
        var clock = new ManualTimeProvider(new DateTimeOffset(2026, 12, 8, 0, 0, 0, TimeSpan.Zero));
        var fake = new Fake(() => Json(Answer([(Redirect + "1", "A"), (Redirect + "slow", "B")])), async (url, ct) =>
        {
            if (url.AbsolutePath.EndsWith("/1", StringComparison.Ordinal)) return Moved("https://news.example.test/a");
            clock.Advance(Timeout);
            await Task.Delay(System.Threading.Timeout.InfiniteTimeSpan, ct);
            throw new InvalidOperationException("not reached");
        });

        var e = await Assert.ThrowsAsync<WebSearchUnavailableException>(() => Search(fake, clock).SearchAsync(Query, 10, TestContext.Current.CancellationToken));

        Assert.Equal("Gemini did not answer within the timeout.", e.Message);
    }

    // Each failure class and its outcome: retried (unavailable), dead-lettered as the query's (rejected: only a 400 about the
    // request, or a blocked query) or as this host's (provider fault: its key, model, project or region); never the key or the
    // body in the message.
    public static TheoryData<string, int, string, Type> Failures => new()
    {
        { "429", 429, "{\"error\":{\"status\":\"RESOURCE_EXHAUSTED\",\"message\":\"BODY-MARKER\"}}", typeof(WebSearchUnavailableException) },
        { "500", 500, "BODY-MARKER", typeof(WebSearchUnavailableException) },
        { "503", 503, "BODY-MARKER", typeof(WebSearchUnavailableException) },
        { "408", 408, "BODY-MARKER", typeof(WebSearchUnavailableException) },
        { "400", 400, "{\"error\":{\"status\":\"INVALID_ARGUMENT\",\"message\":\"BODY-MARKER\"}}", typeof(WebSearchRejectedException) },
        { "400 with an ErrorInfo of another domain", 400, ErrorBody("INVALID_ARGUMENT", "API_KEY_INVALID", "example.com"), typeof(WebSearchRejectedException) },
        { "400 API_KEY_INVALID", 400, ErrorBody("INVALID_ARGUMENT", "API_KEY_INVALID"), typeof(WebSearchProviderFaultException) },
        { "400 SERVICE_DISABLED", 400, ErrorBody("INVALID_ARGUMENT", "SERVICE_DISABLED"), typeof(WebSearchProviderFaultException) },
        { "400 an unlisted reason", 400, ErrorBody("INVALID_ARGUMENT", "SOMETHING_ELSE"), typeof(WebSearchRejectedException) },
        { "400 without a body to read", 400, "BODY-MARKER", typeof(WebSearchUnavailableException) },
        { "400 with another error status", 400, "{\"error\":{\"status\":\"OUT_OF_RANGE\",\"message\":\"BODY-MARKER\"}}", typeof(WebSearchUnavailableException) },
        { "400 over the error cap", 400, "{\"error\":{\"status\":\"INVALID_ARGUMENT\",\"message\":\"" + new string('a', 64 * 1024) + "BODY-MARKER\"}}", typeof(WebSearchUnavailableException) },
        { "400 FAILED_PRECONDITION", 400, "{\"error\":{\"status\":\"FAILED_PRECONDITION\",\"message\":\"BODY-MARKER\"}}", typeof(WebSearchProviderFaultException) },
        { "401", 401, "{\"error\":{\"status\":\"UNAUTHENTICATED\",\"message\":\"BODY-MARKER\"}}", typeof(WebSearchProviderFaultException) },
        { "403", 403, "{\"error\":{\"status\":\"PERMISSION_DENIED\",\"message\":\"BODY-MARKER\"}}", typeof(WebSearchProviderFaultException) },
        { "404", 404, "BODY-MARKER", typeof(WebSearchProviderFaultException) },
        { "302", 302, "BODY-MARKER", typeof(WebSearchProviderFaultException) },
        { "a blocked query", 200, """{"promptFeedback":{"blockReason":"SAFETY"},"note":"BODY-MARKER"}""", typeof(WebSearchRejectedException) },
        { "no candidate", 200, """{"candidates":[],"note":"BODY-MARKER"}""", typeof(WebSearchUnavailableException) },
        { "no candidates field", 200, """{"note":"BODY-MARKER"}""", typeof(WebSearchUnavailableException) },
        { "a blocked candidate without sources", 200, """{"candidates":[{"finishReason":"SAFETY"}],"note":"BODY-MARKER"}""", typeof(WebSearchUnavailableException) },
        { "malformed JSON", 200, "{\"candidates\": [BODY-MARKER", typeof(WebSearchUnavailableException) },
        { "a field of another kind", 200, """{"candidates":{"note":"BODY-MARKER"}}""", typeof(WebSearchUnavailableException) },
        { "chunks of another kind", 200, """{"candidates":[{"groundingMetadata":{"groundingChunks":"BODY-MARKER"}}]}""", typeof(WebSearchUnavailableException) },
        { "over the size cap", 200, "{\"x\":\"" + new string('a', 2 * 1024 * 1024) + "BODY-MARKER\"}", typeof(WebSearchUnavailableException) },
        { "a chunk index given as text", 200, """{"candidates":[{"groundingMetadata":{"groundingChunks":[{"web":{"uri":"https://a.example.test/1","title":"BODY-MARKER"}}],"groundingSupports":[{"segment":{"text":"t"},"groundingChunkIndices":["0"]}]}}]}""", typeof(WebSearchUnavailableException) },
        { "a chunk index null", 200, """{"candidates":[{"groundingMetadata":{"groundingChunks":[{"web":{"uri":"https://a.example.test/1","title":"BODY-MARKER"}}],"groundingSupports":[{"segment":{"text":"t"},"groundingChunkIndices":[null]}]}}]}""", typeof(WebSearchUnavailableException) },
        { "a chunk index not whole", 200, """{"candidates":[{"groundingMetadata":{"groundingChunks":[{"web":{"uri":"https://a.example.test/1","title":"BODY-MARKER"}}],"groundingSupports":[{"segment":{"text":"t"},"groundingChunkIndices":[0.5]}]}}]}""", typeof(WebSearchUnavailableException) },
        { "a blocked candidate citing only a source that is not a web page", 200, """{"candidates":[{"finishReason":"SAFETY","groundingMetadata":{"groundingChunks":[{"image":{"uri":"https://i.example.test/BODY-MARKER.png"}}]}}]}""", typeof(WebSearchUnavailableException) },
    };

    // An error answer as the API documents it: a status and a google.rpc.ErrorInfo detail with its reason and domain.
    private static string ErrorBody(string status, string reason, string domain = "googleapis.com") =>
        $$$"""{"error":{"code":400,"message":"BODY-MARKER","status":"{{{status}}}","details":[{"@type":"type.googleapis.com/google.rpc.ErrorInfo","reason":"{{{reason}}}","domain":"{{{domain}}}","metadata":{"service":"generativelanguage.googleapis.com"}}]}}""";

    [Theory]
    [MemberData(nameof(Failures))]
    public async Task Each_failure_is_retried_or_dead_lettered_without_the_key_or_the_answer(string cell, int status, string body, Type expected)
    {
        var fake = new Fake(() => Json(body, (HttpStatusCode)status));

        var e = await Assert.ThrowsAnyAsync<Exception>(() => Search(fake).SearchAsync(Query, 10, TestContext.Current.CancellationToken));

        Assert.True(expected == e.GetType(), $"{cell}: {e.GetType().Name}");
        Assert.DoesNotContain(Key, e.ToString(), StringComparison.Ordinal);
        Assert.DoesNotContain("BODY-MARKER", e.ToString(), StringComparison.Ordinal);
        Assert.DoesNotContain("王大明", e.ToString(), StringComparison.Ordinal);
    }

    private sealed class NoToken(HttpStatusCode? status) : IGoogleTokens
    {
        public Task<string> AccessAsync(CancellationToken ct) => throw new GoogleApiException(status, "TOKEN-MARKER");
        public Task<string> IdentityAsync(string audience, CancellationToken ct) => throw new NotSupportedException();
    }

    // On Vertex AI no token means nothing is asked: a refused identity is the host's fault, anything else is retried.
    [Theory]
    [InlineData(null, typeof(WebSearchUnavailableException), "No access token for Vertex AI could be obtained.")]
    [InlineData(HttpStatusCode.ServiceUnavailable, typeof(WebSearchUnavailableException), "No access token for Vertex AI could be obtained.")]
    [InlineData(HttpStatusCode.TooManyRequests, typeof(WebSearchUnavailableException), "No access token for Vertex AI could be obtained.")]
    [InlineData(HttpStatusCode.RequestTimeout, typeof(WebSearchUnavailableException), "No access token for Vertex AI could be obtained.")]
    [InlineData(HttpStatusCode.Forbidden, typeof(WebSearchProviderFaultException), "Google refused this host's identity with 403.")]
    [InlineData(HttpStatusCode.BadRequest, typeof(WebSearchProviderFaultException), "Google refused this host's identity with 400.")]
    public async Task Without_an_access_token_vertex_is_asked_nothing(HttpStatusCode? status, Type expected, string message)
    {
        var fake = new Fake(() => Json("{}"));
        var search = new GeminiWebSearch(new HttpClient(fake), GeminiSettings.ReadVertex("p", "global", "m"), WebStub.Dns(), TimeProvider.System, new NoToken(status));

        var e = await Assert.ThrowsAnyAsync<Exception>(() => search.SearchAsync(Query, 10, TestContext.Current.CancellationToken));

        Assert.Equal((expected, message, null), (e.GetType(), e.Message, e.InnerException));
        Assert.Empty(fake.Requests);
    }

    // Unreachable and past the timeout on the API call itself: unavailable.
    [Fact]
    public async Task An_unreachable_or_silent_api_is_unavailable()
    {
        var ct = TestContext.Current.CancellationToken;
        var down = new Fake(() => throw new HttpRequestException("refused", null, HttpStatusCode.ServiceUnavailable));
        Assert.Equal("Gemini could not be reached (Unknown).", (await Assert.ThrowsAsync<WebSearchUnavailableException>(() => Search(down).SearchAsync(Query, 10, ct))).Message);

        var clock = new ManualTimeProvider(new DateTimeOffset(2026, 12, 8, 0, 0, 0, TimeSpan.Zero));
        var silent = new SilentHandler(clock);
        var search = new GeminiWebSearch(new HttpClient(silent), Settings, WebStub.Dns(), clock);
        Assert.Equal("Gemini did not answer within the timeout.", (await Assert.ThrowsAsync<WebSearchUnavailableException>(() => search.SearchAsync(Query, 10, ct))).Message);
    }

    /// <summary>Moves the clock past the timeout, then waits until cancelled.</summary>
    private sealed class SilentHandler(ManualTimeProvider clock) : HttpMessageHandler
    {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            clock.Advance(Timeout);
            await Task.Delay(System.Threading.Timeout.InfiniteTimeSpan, cancellationToken);
            throw new InvalidOperationException("not reached");
        }
    }

    // The caller's own cancellation passes through as a cancellation, not as unavailability.
    [Fact]
    public async Task The_caller_s_cancellation_passes_through()
    {
        using var cancel = new CancellationTokenSource();
        await cancel.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Search(new Fake(() => Json("{}"))).SearchAsync(Query, 10, cancel.Token));
    }

    // The time limit is the provider's own (Search:TimeoutSeconds, read with its settings): unset 10 seconds, else as set and
    // above zero.
    [Theory]
    [InlineData(null, "00:00:10")]
    [InlineData(7.0, "00:00:07")]
    [InlineData(0.0, "Search:TimeoutSeconds must be above zero.")]
    [InlineData(-1.0, "Search:TimeoutSeconds must be above zero.")]
    public void The_time_limit_is_read_with_the_settings(double? seconds, string expected)
    {
        var timeout = seconds is { } s ? TimeSpan.FromSeconds(s) : (TimeSpan?)null;
        var read = Record.Exception(() => Assert.Equal(expected, GeminiSettings.Read("gemini", Key, "m", null, timeout)!.Timeout.ToString()));

        if (read is InvalidOperationException e) Assert.Equal(expected, e.Message);
        else Assert.Null(read);
    }
}

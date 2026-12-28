using System.Net;
using System.Text;
using Aml.Core.Search;
using Aml.Infra.GoogleCloud;
using Aml.Infra.Search.Gemini;

namespace Aml.Tests.Architecture.Search;

[Architecture(typeof(GeminiWebSearch))]
public class GeminiWebSearchFailureTests
{
    private const string Key = "KEY-SECRET-4711";
    private const string Query = "\"王大明\" (詐欺 OR 洗錢)";
    private const string Redirect = "https://vertexaisearch.cloud.google.com/grounding-api-redirect/";
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(10);
    private static readonly GeminiSettings Settings = new(Key, "test-model", new Uri("https://gemini.example.test/"), Timeout);

    private sealed class Fake(Func<HttpResponseMessage> api, Func<Uri, CancellationToken, Task<HttpResponseMessage>>? web = null) : HttpMessageHandler
    {
        private int _asked;
        public int Asked => _asked;

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Interlocked.Increment(ref _asked);
            return web is null || request.RequestUri!.Host == "gemini.example.test" ? api() : await web(request.RequestUri, cancellationToken);
        }
    }

    private static HttpResponseMessage Json(string json, HttpStatusCode status = HttpStatusCode.OK) =>
        new(status) { Content = new StringContent(json, Encoding.UTF8, "application/json") };

    private static HttpResponseMessage Moved(string location) => new(HttpStatusCode.Found) { Headers = { Location = new Uri(location, UriKind.RelativeOrAbsolute) } };

    private static GeminiWebSearch Search(HttpMessageHandler api, TimeProvider? clock = null) =>
        new(new HttpClient(api), Settings, WebStub.Dns(), clock ?? TimeProvider.System);

    [Fact]
    public async Task A_timeout_while_resolving_fails_the_whole_call_as_unavailable()
    {
        var clock = new ManualTimeProvider(new DateTimeOffset(2026, 12, 8, 0, 0, 0, TimeSpan.Zero));
        var fake = new Fake(() => Json($$$"""{"candidates":[{"groundingMetadata":{"groundingChunks":[{"web":{"uri":"{{{Redirect}}}1"}},{"web":{"uri":"{{{Redirect}}}slow"}}]}}]}"""), async (url, ct) =>
        {
            if (url.AbsolutePath.EndsWith("/1", StringComparison.Ordinal)) return Moved("https://news.example.test/a");
            clock.Advance(Timeout);
            await Task.Delay(System.Threading.Timeout.InfiniteTimeSpan, ct);
            throw new InvalidOperationException("not reached");
        });

        var e = await Assert.ThrowsAsync<WebSearchUnavailableException>(() => Search(fake, clock).SearchAsync(Query, 10, TestContext.Current.CancellationToken));

        Assert.Equal("Gemini did not answer within the timeout.", e.Message);
    }

    public static TheoryData<string, int, string, Type> Failures => new()
    {
        { "429", 429, "{\"error\":{\"status\":\"RESOURCE_EXHAUSTED\",\"message\":\"BODY-MARKER\"}}", typeof(WebSearchQuotaSpentException) },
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
        { "a blocked candidate without sources", 200, """{"candidates":[{"finishReason":"SAFETY"}],"note":"BODY-MARKER"}""", typeof(WebSearchUnavailableException) },
        { "malformed JSON", 200, "{\"candidates\": [BODY-MARKER", typeof(WebSearchUnavailableException) },
        { "a field of another kind", 200, """{"candidates":{"note":"BODY-MARKER"}}""", typeof(WebSearchUnavailableException) },
        { "a blocked candidate citing only a source that is not a web page", 200, """{"candidates":[{"finishReason":"SAFETY","groundingMetadata":{"groundingChunks":[{"image":{"uri":"https://i.example.test/BODY-MARKER.png"}}]}}]}""", typeof(WebSearchUnavailableException) },
    };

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

    [Theory]
    [InlineData("1800", 1800)]
    [InlineData("soon", null)]
    [InlineData(null, null)]
    public async Task A_spent_quota_says_the_time_the_provider_told_and_none_when_it_cannot_be_read(string? retryAfter, int? seconds)
    {
        var reply = Json("{}", HttpStatusCode.TooManyRequests);
        reply.Headers.TryAddWithoutValidation("Retry-After", retryAfter);

        var e = await Assert.ThrowsAsync<WebSearchQuotaSpentException>(() => Search(new Fake(() => reply)).SearchAsync(Query, 10, TestContext.Current.CancellationToken));

        Assert.Equal(seconds, e.RetryAfter?.TotalSeconds);
    }

    private sealed class NoToken(HttpStatusCode? status) : IGoogleTokens
    {
        public Task<string> AccessAsync(CancellationToken ct) => throw new GoogleApiException(status, "TOKEN-MARKER");
        public Task<string> IdentityAsync(string audience, CancellationToken ct) => throw new NotSupportedException();
    }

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
        Assert.Equal(0, fake.Asked);
    }

    [Fact]
    public async Task An_unreachable_or_silent_api_is_unavailable()
    {
        var ct = TestContext.Current.CancellationToken;
        var down = new Fake(() => throw new HttpRequestException("refused", null, HttpStatusCode.ServiceUnavailable));
        Assert.Equal("Gemini could not be reached (Unknown).", (await Assert.ThrowsAsync<WebSearchUnavailableException>(() => Search(down).SearchAsync(Query, 10, ct))).Message);

        var clock = new ManualTimeProvider(new DateTimeOffset(2026, 12, 8, 0, 0, 0, TimeSpan.Zero));
        Assert.Equal("Gemini did not answer within the timeout.", (await Assert.ThrowsAsync<WebSearchUnavailableException>(() => Search(new SilentHandler(clock), clock).SearchAsync(Query, 10, ct))).Message);
    }

    private sealed class SilentHandler(ManualTimeProvider clock) : HttpMessageHandler
    {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            clock.Advance(Timeout);
            await Task.Delay(System.Threading.Timeout.InfiniteTimeSpan, cancellationToken);
            throw new InvalidOperationException("not reached");
        }
    }

    [Fact]
    public async Task The_caller_s_cancellation_passes_through()
    {
        using var cancel = new CancellationTokenSource();
        await cancel.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Search(new Fake(() => Json("{}"))).SearchAsync(Query, 10, cancel.Token));
    }

    [Theory]
    [InlineData(null, "00:00:10")]
    [InlineData(7.0, "00:00:07")]
    [InlineData(0.0, "Search:TimeoutSeconds must be above zero.")]
    public void The_time_limit_is_read_with_the_settings(double? seconds, string expected)
    {
        var settings = GeminiSettings.Read("gemini", Key, "m", null)!;
        var read = Record.Exception(() => Assert.Equal(expected, (seconds is { } s ? settings.Within(TimeSpan.FromSeconds(s)) : settings).Timeout.ToString()));

        if (read is InvalidOperationException e) Assert.Equal(expected, e.Message);
        else Assert.Null(read);
    }

    [Theory]
    [InlineData(0, true, false)]
    [InlineData(1, true, true)]
    [InlineData(0, false, false)]
    [InlineData(1, false, true)]
    public async Task An_answer_is_read_up_to_its_size_cap(int over, bool declared, bool refused)
    {
        const string head = "{\"candidates\":[{\"finishReason\":\"STOP\"}],\"pad\":\"";
        var body = Encoding.UTF8.GetBytes(head + new string('a', GenerateContentCall.MaxAnswerBytes + over - head.Length - 2) + "\"}");
        Assert.Equal(GenerateContentCall.MaxAnswerBytes + over, body.Length);
        var fake = new Fake(() => new HttpResponseMessage(HttpStatusCode.OK) { Content = declared ? new ByteArrayContent(body) : new UndeclaredLength(body) });

        var call = Search(fake).SearchAsync(Query, 10, TestContext.Current.CancellationToken);

        if (refused) Assert.Equal($"Gemini's answer is over {GenerateContentCall.MaxAnswerBytes} bytes.", (await Assert.ThrowsAsync<WebSearchUnavailableException>(() => call)).Message);
        else Assert.Empty((await call).Results);
    }

    private sealed class UndeclaredLength(byte[] body) : HttpContent
    {
        protected override Task SerializeToStreamAsync(Stream stream, TransportContext? context) => stream.WriteAsync(body).AsTask();

        protected override Task<Stream> CreateContentReadStreamAsync() => Task.FromResult<Stream>(new MemoryStream(body));

        protected override bool TryComputeLength(out long length)
        {
            length = 0;
            return false;
        }
    }
}

using System.Diagnostics;
using System.Net;
using System.Text;
using System.Text.Json.Nodes;
using Aml.Core.Search;
using Aml.Infra.Search;

namespace Aml.Tests.Unit.Pages;

/// <summary>
/// The Gemini provider of the grounding search (external-sources.md#the-gemini-provider): the request it sends, how an answer's
/// grounding metadata becomes results, how a redirect link is resolved, each failure's outcome, and its settings. Every answer
/// is invented and served by a fake handler; nothing reaches Google.
/// </summary>
public class GeminiWebSearchTests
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
        public List<Sent> Requests { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var headers = request.Headers.Concat(request.Content?.Headers ?? Enumerable.Empty<KeyValuePair<string, IEnumerable<string>>>())
                .Select(h => $"{h.Key}: {string.Join(",", h.Value)}").ToList();
            var body = request.Content is null ? "" : await request.Content.ReadAsStringAsync(cancellationToken);
            lock (Requests) Requests.Add(new(request.Method.Method, request.RequestUri!.AbsoluteUri, headers, body));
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

    private static string Row(WebSearchResult r) => $"{r.Rank}|{r.Url}|{r.Title}|{r.Snippet}|{r.Unresolved}";

    // The request: one POST to the model's generateContent, the query the only content, the key in its header only, and
    // nothing else; a redirect hop carries neither key nor body. The search suggestions come back with the results.
    [Fact]
    public async Task One_request_carries_the_query_alone_and_the_key_only_in_its_header()
    {
        var fake = new Fake(() => Json(Answer([(Redirect + "a", "news.example.test")])), (_, _) => Task.FromResult(Moved("https://news.example.test/a")));

        var answer = await Search(fake).SearchAsync(Query, 10, TestContext.Current.CancellationToken);

        Assert.Equal("<div>suggestions</div>", answer.SearchSuggestions);
        Assert.Equal(["1|https://news.example.test/a|news.example.test||"], answer.Results.Select(Row));
        Assert.Equal(2, fake.Requests.Count);
        var api = fake.Requests[0];
        Assert.Equal(("POST", "https://gemini.example.test/v1beta/models/test-model:generateContent"), (api.Method, api.Url));
        Assert.Equal([$"x-goog-api-key: {Key}", "Accept: application/json", "Content-Type: application/json; charset=utf-8"], api.Headers);
        var expected = JsonNode.Parse("""{"contents":[{"parts":[{"text":""}]}],"tools":[{"google_search":{}}]}""")!;
        expected["contents"]![0]!["parts"]![0]!["text"] = Query;
        Assert.True(JsonNode.DeepEquals(expected, JsonNode.Parse(api.Body)), api.Body);
        Assert.Contains("王大明", api.Body, StringComparison.Ordinal); // UTF-8, not escaped
        Assert.DoesNotContain(Key, api.Url, StringComparison.Ordinal);
        var hop = fake.Requests[1];
        Assert.Equal(("GET", Redirect + "a", 0, ""), (hop.Method, hop.Url, hop.Headers.Count, hop.Body));
    }

    // Each cell of the mapping from grounding metadata to results (rank|url|title|snippet|unresolved), the links direct.
    public static TheoryData<string, string, int, string[]> Shapes => new()
    {
        {
            "sources with segments", Answer([("https://a.example.test/1", "A"), ("https://b.example.test/2", "B")], [("甲事", [0]), ("乙事", [0, 1])]), 10,
            ["1|https://a.example.test/1|A|甲事 乙事|", "2|https://b.example.test/2|B|乙事|"]
        },
        { "sources without segments", Answer([("https://a.example.test/1", "A")]), 10, ["1|https://a.example.test/1|A||"] },
        { "no grounding metadata, ended STOP", """{"candidates":[{"content":{"parts":[{"text":"x"}]},"finishReason":"STOP"}]}""", 10, [] },
        { "metadata without chunks, ended MAX_TOKENS", """{"candidates":[{"finishReason":"MAX_TOKENS","groundingMetadata":{"webSearchQueries":["q"]}}]}""", 10, [] },
        { "duplicate chunks", Answer([("https://a.example.test/1", "A"), ("https://a.example.test/1", "A")]), 10, ["1|https://a.example.test/1|A||", "2|https://a.example.test/1|A||"] },
        {
            "more chunks than count", Answer([("https://a.example.test/1", "A"), ("https://b.example.test/2", "B"), ("https://c.example.test/3", "C")]), 2,
            ["1|https://a.example.test/1|A||", "2|https://b.example.test/2|B||"]
        },
        { "chunk without uri", Answer([(null, "A"), ("https://b.example.test/2", "B")]), 10, ["1||A||", "2|https://b.example.test/2|B||"] },
        { "empty title", Answer([("https://a.example.test/1", ""), ("https://b.example.test/2", " ")]), 10, ["1|https://a.example.test/1|||", "2|https://b.example.test/2|||"] },
        // The provider's text trimmed where the result is made: a title or link blank after trimming is absent.
        {
            "white space around a title and a link", Answer([("  https://a.example.test/1 ", " 　A  "), (" \t", "B"), ("https://c.example.test/3", " \n")]), 10,
            ["1|https://a.example.test/1|A||", "2||B||", "3|https://c.example.test/3|||"]
        },
        {
            "a source that is not a web page takes no rank",
            """{"candidates":[{"finishReason":"STOP","groundingMetadata":{"groundingChunks":[{"image":{"uri":"https://i.example.test/x.png"}},{"web":{"uri":"https://a.example.test/1","title":"A"}}]}}]}""", 10,
            ["1|https://a.example.test/1|A||"]
        },
        {
            "a blocked candidate that still cites sources", Answer([("https://a.example.test/1", "A")], finish: "SAFETY"), 10, ["1|https://a.example.test/1|A||"]
        },
        {
            "chunk indexes out of range are ignored", Answer([("https://a.example.test/1", "A")], [("甲事", [-1, 99]), ("乙事", [0])]), 10, ["1|https://a.example.test/1|A|乙事|"]
        },
        {
            "only a source that is not a web page, ended STOP",
            """{"candidates":[{"finishReason":"STOP","groundingMetadata":{"groundingChunks":[{"image":{"uri":"https://i.example.test/x.png"}}]}}]}""", 10, []
        },
    };

    [Theory]
    [MemberData(nameof(Shapes))]
    public async Task Grounding_sources_become_the_results_in_their_order(string shape, string answer, int count, string[] expected)
    {
        var fake = new Fake(() => Json(answer));

        var results = (await Search(fake).SearchAsync(Query, count, TestContext.Current.CancellationToken)).Results;

        Assert.True(expected.SequenceEqual(results.Select(Row)), $"{shape}: {string.Join(" / ", results.Select(Row))}");
        Assert.Single(fake.Requests); // direct links: no request but the API call
    }

    // The snippet is cut at 300 characters: joined segments, exactly 300 kept, 301 cut, a surrogate pair straddling the cut dropped whole.
    public static TheoryData<string, string[], string> Snippets => new()
    {
        { "two segments joined and cut", [new string('長', 200), new string('句', 200)], new string('長', 200) + " " + new string('句', 99) },
        { "exactly 300", [new string('a', 300)], new string('a', 300) },
        { "301", [new string('a', 301)], new string('a', 300) },
        { "a surrogate pair at 300 and 301", [new string('a', 299) + "𠀋b"], new string('a', 299) },
    };

    private static readonly int[] FirstChunk = [0];

    [Theory]
    [MemberData(nameof(Snippets))]
    public async Task A_snippet_is_cut_at_300_characters(string cell, string[] segments, string expected)
    {
        var fake = new Fake(() => Json(Answer([("https://a.example.test/1", "A")], [.. segments.Select(s => (s, FirstChunk))])));

        var result = Assert.Single((await Search(fake).SearchAsync(Query, 10, TestContext.Current.CancellationToken)).Results);

        Assert.True(expected == result.Snippet, $"{cell}: {result.Snippet?.Length}");
    }

    // The answer's size cap: exactly MaxAnswerBytes is read; one byte more is refused, whether its length is declared or not.
    [Theory]
    [InlineData(0, true, false)]
    [InlineData(1, true, true)]
    [InlineData(0, false, false)]
    [InlineData(1, false, true)]
    public async Task An_answer_is_read_up_to_its_size_cap(int over, bool declared, bool refused)
    {
        const string head = "{\"candidates\":[{\"finishReason\":\"STOP\"}],\"pad\":\"";
        var body = Encoding.UTF8.GetBytes(head + new string('a', GeminiWebSearch.MaxAnswerBytes + over - head.Length - 2) + "\"}");
        Assert.Equal(GeminiWebSearch.MaxAnswerBytes + over, body.Length);
        var fake = new Fake(() => new HttpResponseMessage(HttpStatusCode.OK) { Content = declared ? new ByteArrayContent(body) : new UndeclaredLength(body) });

        var call = Search(fake).SearchAsync(Query, 10, TestContext.Current.CancellationToken);

        if (refused) Assert.Equal($"Gemini's answer is over {GeminiWebSearch.MaxAnswerBytes} bytes.", (await Assert.ThrowsAsync<WebSearchUnavailableException>(() => call)).Message);
        else Assert.Empty((await call).Results);
    }

    /// <summary>A body sent without a Content-Length (chunked).</summary>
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

    // Each cell of the redirect resolution: the link's hops (URL → Location, or a status), the result's URL or why not, and
    // the hop requests made. intranet.example.test resolves to a private address.
    public static TheoryData<string, string, string?, string?, int> Redirects => new()
    {
        { "direct link", "https://news.example.test/a", "https://news.example.test/a", null, 0 },
        { "one hop", Redirect + "1", "https://news.example.test/a", null, 1 },
        { "two hops", Redirect + "2", "https://news.example.test/b", null, 2 },
        { "a loop", Redirect + "loop", null, "TOO_MANY_REDIRECTS", 5 },
        { "over the hop limit", Redirect + "chain0", null, "TOO_MANY_REDIRECTS", 5 },
        { "exactly 5 hops landing on a real host", Redirect + "five-1", "https://news.example.test/five", null, 5 },
        { "6 hops", Redirect + "six-1", null, "TOO_MANY_REDIRECTS", 5 },
        { "a hop to a private address", Redirect + "private", null, "URL_NOT_ALLOWED", 1 },
        { "a hop to an IP literal in a private range", Redirect + "literal", null, "URL_NOT_ALLOWED", 1 },
        { "a hop leaving http", Redirect + "ftp", null, "URL_NOT_ALLOWED", 1 },
        { "a relative Location", Redirect + "relative", "https://news.example.test/c", null, 2 },
        { "a hop answered without a redirect", Redirect + "gone", null, "HTTP_STATUS:404", 1 },
        { "a 3xx without a Location", Redirect + "nolocation", null, "HTTP_STATUS:302", 1 },
        { "a hop that cannot connect", Redirect + "down", null, "UNREACHABLE", 1 },
        { "a final host that does not resolve", Redirect + "nodns", null, "UNREACHABLE", 1 },
        { "a link that is no absolute URL", "not a url", null, "URL_NOT_ALLOWED", 0 },
    };

    private static Task<HttpResponseMessage> Hop(Uri url, CancellationToken ct) => Task.FromResult(url.AbsolutePath.Split('/')[^1] switch
    {
        "1" => Moved("https://news.example.test/a"),
        "2" => Moved(Redirect + "1b"),
        "1b" => Moved("https://news.example.test/b"),
        "loop" => Moved(Redirect + "loop"),
        var s when s.StartsWith("chain", StringComparison.Ordinal) => Moved(Redirect + "chain" + (int.Parse(s[5..], System.Globalization.CultureInfo.InvariantCulture) + 1)),
        // five-<i> and six-<i>: hop i of 5 or 6, the last landing on a real host.
        var s when s.StartsWith("five-", StringComparison.Ordinal) || s.StartsWith("six-", StringComparison.Ordinal) => Chain(s),
        "private" => Moved("https://intranet.example.test/x"),
        "literal" => Moved("http://10.1.2.3/x"),
        "ftp" => Moved("ftp://news.example.test/a"),
        "relative" => Moved("/grounding-api-redirect/relative2"),
        "relative2" => Moved("https://news.example.test/c"),
        "nolocation" => new HttpResponseMessage(HttpStatusCode.Found),
        "down" => throw new HttpRequestException("connection refused"),
        "nodns" => Moved("https://nodns.example.test/x"),
        _ => new HttpResponseMessage(HttpStatusCode.NotFound),
    });

    private static HttpResponseMessage Chain(string step)
    {
        var (name, i) = (step[..step.IndexOf('-', StringComparison.Ordinal)], int.Parse(step[(step.IndexOf('-', StringComparison.Ordinal) + 1)..], System.Globalization.CultureInfo.InvariantCulture));
        return Moved(i == (name == "five" ? 5 : 6) ? $"https://news.example.test/{name}" : $"{Redirect}{name}-{i + 1}");
    }

    // The connect step checks the address again: a redirect host whose DNS answer turns private between the guard's check and
    // the connect is refused there (URL_NOT_ALLOWED), through the production handler; nothing is connected.
    [Fact]
    public async Task A_dns_answer_that_changes_before_the_connect_is_refused_at_the_connect()
    {
        var lookups = 0;
        Task<IPAddress[]> Resolve(string host, CancellationToken _) =>
            Task.FromResult(host == "vertexaisearch.cloud.google.com" && Interlocked.Increment(ref lookups) > 1 ? [IPAddress.Parse("10.0.0.9")] : new[] { WebStub.Public });
        using var api = new ApiOnly(Json(Answer([(Redirect + "1", "A")]))) { InnerHandler = GeminiWebSearch.Handler(Resolve) };
        var search = new GeminiWebSearch(new HttpClient(api), Settings, Resolve, TimeProvider.System);

        var result = Assert.Single((await search.SearchAsync(Query, 10, TestContext.Current.CancellationToken)).Results);

        Assert.Equal((null, "URL_NOT_ALLOWED"), (result.Url, result.Unresolved));
        Assert.Equal(2, lookups); // the guard's check, then the connect's
    }

    /// <summary>Answers the API call itself; passes every other request to the production handler.</summary>
    private sealed class ApiOnly(HttpResponseMessage answer) : DelegatingHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            request.RequestUri!.Host == "gemini.example.test" ? Task.FromResult(answer) : base.SendAsync(request, cancellationToken);
    }

    [Theory]
    [MemberData(nameof(Redirects))]
    public async Task A_redirect_link_is_resolved_to_its_real_url_through_the_guard(string cell, string link, string? url, string? unresolved, int hops)
    {
        var fake = new Fake(() => Json(Answer([(link, "T")])), Hop);
        var search = new GeminiWebSearch(new HttpClient(fake), Settings,
            WebStub.Dns(new Dictionary<string, string[]> { ["intranet.example.test"] = ["10.0.0.5"] }, new Dictionary<string, Exception> { ["nodns.example.test"] = new System.Net.Sockets.SocketException() }),
            TimeProvider.System);

        var result = Assert.Single((await search.SearchAsync(Query, 10, TestContext.Current.CancellationToken)).Results);

        Assert.Equal((url, unresolved), (result.Url, result.Unresolved));
        Assert.True(hops == fake.Requests.Count - 1, $"{cell}: {fake.Requests.Count - 1} hops");
        Assert.All(fake.Requests.Skip(1), r => Assert.StartsWith("https://vertexaisearch.cloud.google.com/", r.Url, StringComparison.Ordinal));
    }

    // The same redirect link cited twice is resolved once.
    [Fact]
    public async Task A_link_cited_twice_is_resolved_once()
    {
        var fake = new Fake(() => Json(Answer([(Redirect + "1", "A"), (Redirect + "1", "A")])), Hop);

        var results = (await Search(fake).SearchAsync(Query, 10, TestContext.Current.CancellationToken)).Results;

        Assert.Equal(["1|https://news.example.test/a|A||", "2|https://news.example.test/a|A||"], results.Select(Row));
        Assert.Equal(2, fake.Requests.Count);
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

    // What an operator reads: the status, and for a 400 the provider's error status or host reason, a code only.
    [Theory]
    [InlineData(400, "{\"error\":{\"status\":\"INVALID_ARGUMENT\"}}", "Gemini refused the query with 400.")]
    [InlineData(400, "{\"error\":{\"status\":\"FAILED_PRECONDITION\"}}", "Gemini refused this host's request with 400 (FAILED_PRECONDITION).")]
    [InlineData(400, """{"error":{"status":"INVALID_ARGUMENT","details":[{"@type":"type.googleapis.com/google.rpc.ErrorInfo","reason":"API_KEY_INVALID","domain":"googleapis.com"}]}}""",
        "Gemini refused this host's request with 400 (API_KEY_INVALID).")]
    [InlineData(400, "{\"error\":{\"status\":\"FAILED PRECONDITION <b>\"}}", "Gemini answered 400 with an error it could not classify (?).")]
    [InlineData(400, "not json", "Gemini answered 400 with an error it could not classify (none readable).")]
    [InlineData(401, "{\"error\":{\"status\":\"UNAUTHENTICATED\"}}", "Gemini refused this host's request with 401.")]
    [InlineData(403, "", "Gemini refused this host's request with 403.")]
    [InlineData(404, "", "Gemini refused this host's request with 404.")]
    public async Task A_refusal_names_its_status_and_whose_it_is(int status, string body, string message)
    {
        var e = await Assert.ThrowsAnyAsync<Exception>(() => Search(new Fake(() => Json(body, (HttpStatusCode)status))).SearchAsync(Query, 10, TestContext.Current.CancellationToken));

        Assert.Equal(message, e.Message);
    }

    // An answer that does not parse: no exception carries the parser's message, which quotes the answer (here the bad literal).
    [Theory]
    [InlineData("{\"candidates\": falsQZ7}", "falsQZ")]
    [InlineData("{\"candidates\": [nulQZ7]}", "nulQZ")]
    public async Task An_answer_that_does_not_parse_is_unavailable_and_its_text_is_quoted_nowhere(string body, string token)
    {
        var e = await Assert.ThrowsAsync<WebSearchUnavailableException>(() => Search(new Fake(() => Json(body))).SearchAsync(Query, 10, TestContext.Current.CancellationToken));

        Assert.Equal(("Gemini's answer is not JSON.", null), (e.Message, e.InnerException));
        Assert.DoesNotContain(token, e.ToString(), StringComparison.Ordinal);
    }

    // A key no header may carry (white space, a control or non-ASCII character), however it reached the client: the call is
    // refused before anything is sent, and no exception of this client, message or ToString, holds the key.
    [Theory]
    [InlineData(Key + "\n")]
    [InlineData(Key + " ")]
    [InlineData("KEY SECRET-4711")]
    [InlineData("KEY-SECRET-4711é")]
    [InlineData("KEY-SECRET\t4711")]
    public async Task A_key_no_header_may_carry_is_refused_before_sending_without_the_key_in_any_exception(string key)
    {
        var fake = new Fake(() => Json("{}"));
        var search = new GeminiWebSearch(new HttpClient(fake), Settings with { ApiKey = key }, WebStub.Dns(), TimeProvider.System);

        var e = await Assert.ThrowsAnyAsync<Exception>(() => search.SearchAsync(Query, 10, TestContext.Current.CancellationToken));

        Assert.IsType<WebSearchProviderFaultException>(e);
        Assert.Equal("Search:Gemini:ApiKey is not a valid header value.", e.Message);
        Assert.DoesNotContain("SECRET", e.ToString(), StringComparison.Ordinal);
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

    // Each cell of the settings: no provider, a working one, and each error stopping the start without the key in its message.
    public static TheoryData<string?, string?, string?, string?, string> SettingRows => new()
    {
        // provider, key, model, base URL → the base URL used, or the error, or "none"
        { null, null, null, null, "none" },
        { "", null, null, null, "none" },
        { null, Key, null, null, "none" },
        { "gemini", Key, "m-1.5_x", null, "https://generativelanguage.googleapis.com/" },
        { "Gemini", Key, "m", "https://proxy.example.test/gl", "https://proxy.example.test/gl/" },
        { "bing", Key, "m", null, "Search:Provider names an unknown provider; the one built is \"gemini\"." },
        { "gemini", null, "m", null, "Search:Provider is gemini but Search:Gemini:ApiKey is not set." },
        { "gemini", "", "m", null, "Search:Gemini:ApiKey is set but empty." },
        { null, " ", null, null, "Search:Gemini:ApiKey is set but empty." },
        { "gemini", Key, null, null, "Search:Provider is gemini but Search:Gemini:Model is not set." },
        { "gemini", Key, "models/m", null, "Search:Gemini:Model must be a model name of letters, digits, '.', '-' and '_'." },
        { "gemini", Key, "m:x", null, "Search:Gemini:Model must be a model name of letters, digits, '.', '-' and '_'." },
        { "gemini", Key, "m", "http://gemini.example.test/", "Search:Gemini:BaseUrl must be an absolute https URL without user info, query or fragment." },
        { "gemini", Key, "m", "not a url", "Search:Gemini:BaseUrl must be an absolute https URL without user info, query or fragment." },
        { "gemini", Key, "m", "https://user:KEY-SECRET-4711@gemini.example.test/", "Search:Gemini:BaseUrl must be an absolute https URL without user info, query or fragment." },
        { "gemini", Key, "m", "https://gemini.example.test/?key=KEY-SECRET-4711", "Search:Gemini:BaseUrl must be an absolute https URL without user info, query or fragment." },
        { "gemini", Key, "m", "https://gemini.example.test/#KEY-SECRET-4711", "Search:Gemini:BaseUrl must be an absolute https URL without user info, query or fragment." },
        { "gemini", Key, "m", "", "https://generativelanguage.googleapis.com/" },
        { "gemini", Key + "\n", "m", null, "Search:Gemini:ApiKey must be visible ASCII characters with no white space." },
        { "gemini", "\r\n" + Key, "m", null, "Search:Gemini:ApiKey must be visible ASCII characters with no white space." },
        { "gemini", "KEY SECRET-4711", "m", null, "Search:Gemini:ApiKey must be visible ASCII characters with no white space." },
        { "gemini", "KEY-SECRET-4711é", "m", null, "Search:Gemini:ApiKey must be visible ASCII characters with no white space." },
        { "gemini", "KEY-SECRET\u00004711", "m", null, "Search:Gemini:ApiKey must be visible ASCII characters with no white space." },
        { null, Key + "\n", null, null, "Search:Gemini:ApiKey must be visible ASCII characters with no white space." },
    };

    [Theory]
    [MemberData(nameof(SettingRows))]
    public void Settings_are_read_or_stop_the_start_without_the_key(string? provider, string? key, string? model, string? baseUrl, string expected)
    {
        try
        {
            var settings = GeminiWebSearch.Settings(provider, key, model, baseUrl);
            Assert.Equal(expected, settings?.BaseUrl.AbsoluteUri ?? "none");
            if (settings is not null) Assert.Equal((key, model), (settings.ApiKey, settings.Model));
            Assert.DoesNotContain("SECRET", settings?.ToString() ?? "", StringComparison.Ordinal);
        }
        catch (InvalidOperationException e)
        {
            Assert.Equal(expected, e.Message);
            Assert.DoesNotContain("SECRET", e.ToString(), StringComparison.Ordinal);
        }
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
        var read = Record.Exception(() => Assert.Equal(expected, GeminiWebSearch.Settings("gemini", Key, "m", null, timeout)!.Timeout.ToString()));

        if (read is InvalidOperationException e) Assert.Equal(expected, e.Message);
        else Assert.Null(read);
    }

    // The production handler: the guard's (no automatic redirect, no proxy, no cookie, a guarded connect) and no trace header.
    [Fact]
    public void The_handler_follows_no_redirect_and_propagates_no_trace_context()
    {
        using var handler = Assert.IsType<SocketsHttpHandler>(GeminiWebSearch.Handler(WebStub.Dns()));
        Assert.Equal((false, false, false), (handler.AllowAutoRedirect, handler.UseProxy, handler.UseCookies));
        Assert.NotNull(handler.ConnectCallback);
        Assert.IsType(DistributedContextPropagator.CreateNoOutputPropagator().GetType(), handler.ActivityHeadersPropagator);
    }

    // The filter: an unresolved link is LINK_UNRESOLVED with its reason and no URL; a result with no URL is URL_REFUSED.
    [Fact]
    public void An_unresolved_link_is_link_unresolved_and_a_missing_url_is_url_refused()
    {
        var results = SearchFilter.Filter([(1, [new WebSearchResult(1, null, "A", null, "TOO_MANY_REDIRECTS"), new WebSearchResult(2, null, "B", null)])], ["news.example.test"]);

        Assert.Equal([(null, SearchResultOutcome.LinkUnresolved, "TOO_MANY_REDIRECTS"), (null, SearchResultOutcome.UrlRefused, "no URL")],
            results.Select(r => (r.Url, r.Outcome, r.Rule)));
    }
}

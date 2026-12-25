using System.Diagnostics;
using System.Net;
using System.Text;
using System.Text.Json.Nodes;
using Aml.Core.Search;
using Aml.Infra.GoogleCloud;
using Aml.Infra.Search.Gemini;

namespace Aml.Tests.Unit.Search;

/// <summary>
/// The Gemini provider of the grounding search (external-sources.md#the-gemini-provider): the request it sends, how an answer's
/// grounding metadata becomes results, how a redirect link is resolved, a refusal's message, and its settings. Every answer
/// is invented and served by a fake handler; nothing reaches Google.
/// </summary>
[Unit(typeof(GeminiWebSearch))]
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
        var api = fake.Requests.ElementAt(0);
        Assert.Equal(("POST", "https://gemini.example.test/v1beta/models/test-model:generateContent"), (api.Method, api.Url));
        Assert.Equal([$"x-goog-api-key: {Key}", "Accept: application/json", "Content-Type: application/json; charset=utf-8"], api.Headers);
        var expected = JsonNode.Parse("""{"contents":[{"parts":[{"text":""}]}],"tools":[{"google_search":{}}]}""")!;
        expected["contents"]![0]!["parts"]![0]!["text"] = Query;
        Assert.True(JsonNode.DeepEquals(expected, JsonNode.Parse(api.Body)), api.Body);
        Assert.Contains("王大明", api.Body, StringComparison.Ordinal); // UTF-8, not escaped
        Assert.DoesNotContain(Key, api.Url, StringComparison.Ordinal);
        var hop = fake.Requests.ElementAt(1);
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

    // Each cell of the settings: no provider, a working one, and each error stopping the start without the key in its message.
    public static TheoryData<string?, string?, string?, string?, string> SettingRows => new()
    {
        // provider, key, model, base URL → the base URL used, or the error, or "none"
        { null, null, null, null, "none" },
        { "", null, null, null, "none" },
        { null, Key, null, null, "none" },
        { "gemini", Key, "m-1.5_x", null, "https://generativelanguage.googleapis.com/" },
        { "Gemini", Key, "m", "https://proxy.example.test/gl", "https://proxy.example.test/gl/" },
        { "bing", Key, "m", null, "Search:Provider names an unknown provider; those built are \"gemini\" and \"vertex\"." },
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
            var settings = GeminiSettings.Read(provider, key, model, baseUrl);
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

    private sealed class Tokens : IGoogleTokens
    {
        public Task<string> AccessAsync(CancellationToken ct) => Task.FromResult("ya29.x");
        public Task<string> IdentityAsync(string audience, CancellationToken ct) => throw new NotSupportedException();
    }

    // Vertex AI: the same answer read, asked at the project's own URL with this host's token, the content's role given.
    [Theory]
    [InlineData("asia-east1", "https://asia-east1-aiplatform.googleapis.com/v1/projects/p-1/locations/asia-east1/publishers/google/models/m-1.5:generateContent")]
    [InlineData("global", "https://aiplatform.googleapis.com/v1/projects/p-1/locations/global/publishers/google/models/m-1.5:generateContent")]
    [InlineData("us", "https://aiplatform.us.rep.googleapis.com/v1/projects/p-1/locations/us/publishers/google/models/m-1.5:generateContent")]
    [InlineData("eu", "https://aiplatform.eu.rep.googleapis.com/v1/projects/p-1/locations/eu/publishers/google/models/m-1.5:generateContent")]
    public async Task On_vertex_the_query_alone_is_sent_with_the_host_s_token(string location, string url)
    {
        var fake = new Fake(() => new HttpResponseMessage(HttpStatusCode.OK), (asked, _) => Task.FromResult(
            asked.AbsoluteUri == url ? Json(Answer([(Redirect + "a", "news.example.test")])) : Moved("https://news.example.test/a")));
        var search = new GeminiWebSearch(new HttpClient(fake), GeminiSettings.ReadVertex("p-1", location, "m-1.5"), WebStub.Dns(), TimeProvider.System, new Tokens());

        var answer = await search.SearchAsync(Query, 10, TestContext.Current.CancellationToken);

        Assert.Equal("vertex", search.Provider);
        Assert.Equal(["1|https://news.example.test/a|news.example.test||"], answer.Results.Select(Row));
        var api = fake.Requests.ElementAt(0);
        Assert.Equal(("POST", url), (api.Method, api.Url));
        Assert.Equal(["Authorization: Bearer ya29.x", "Accept: application/json", "Content-Type: application/json; charset=utf-8"], api.Headers);
        var expected = JsonNode.Parse("""{"contents":[{"role":"user","parts":[{"text":""}]}],"tools":[{"googleSearch":{}}]}""")!;
        expected["contents"]![0]!["parts"]![0]!["text"] = Query;
        Assert.True(JsonNode.DeepEquals(expected, JsonNode.Parse(api.Body)), api.Body);
        Assert.Empty(fake.Requests.ElementAt(1).Headers); // the redirect hop: no token
    }

    [Theory]
    [InlineData(null, "global", "m", "Search:Provider is vertex but GoogleCloud:Project is not set.")]
    [InlineData("SECRET/x", "global", "m", "GoogleCloud:Project must be a project id of lower-case letters, digits and '-'.")]
    [InlineData("p", null, "m", "Search:Provider is vertex but Search:Vertex:Location is not set.")]
    [InlineData("p", "SECRET.example/x-1", "m", "Search:Vertex:Location must be a region such as asia-east1, us, eu or global.")]
    [InlineData("p", "-asia", "m", "Search:Vertex:Location must be a region such as asia-east1, us, eu or global.")]
    [InlineData("p", "asia", "m", "Search:Vertex:Location must be a region such as asia-east1, us, eu or global.")]
    [InlineData("p", "global", null, "Search:Provider is vertex but Search:Vertex:Model is not set.")]
    [InlineData("p", "global", "SECRET/m", "Search:Vertex:Model must be a model name of letters, digits, '.', '-' and '_'.")]
    public void Vertex_settings_that_cannot_work_stop_the_start_naming_the_setting(string? project, string? location, string? model, string message) =>
        Assert.Equal(message, Assert.Throws<InvalidOperationException>(() => GeminiSettings.ReadVertex(project, location, model)).Message);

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
        var results = SearchFilter.Joined([], 1, SearchFilter.Judge([new WebSearchResult(1, null, "A", null, "TOO_MANY_REDIRECTS"), new WebSearchResult(2, null, "B", null)], ["news.example.test"]));

        Assert.Equal([(null, SearchResultOutcome.LinkUnresolved, "TOO_MANY_REDIRECTS"), (null, SearchResultOutcome.UrlRefused, "no URL")],
            results.Select(r => (r.Url, r.Outcome, r.Rule)));
    }
}

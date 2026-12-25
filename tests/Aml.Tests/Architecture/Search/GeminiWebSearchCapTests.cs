using System.Net;
using System.Text;
using System.Text.Json.Nodes;
using Aml.Core.Search;
using Aml.Infra.Search.Gemini;

namespace Aml.Tests.Architecture.Search;

/// <summary>
/// The Gemini provider of the grounding search (external-sources.md#the-gemini-provider): an answer is read up to its
/// size cap. The answer is invented and served by a fake handler; nothing reaches Google.
/// </summary>
[Architecture(typeof(GeminiWebSearch))]
public class GeminiWebSearchCapTests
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

    // The snippet is cut at 300 characters: joined segments, exactly 300 kept, 301 cut, a surrogate pair straddling the cut dropped whole.
    public static TheoryData<string, string[], string> Snippets => new()
    {
        { "two segments joined and cut", [new string('長', 200), new string('句', 200)], new string('長', 200) + " " + new string('句', 99) },
        { "exactly 300", [new string('a', 300)], new string('a', 300) },
        { "301", [new string('a', 301)], new string('a', 300) },
        { "a surrogate pair at 300 and 301", [new string('a', 299) + "𠀋b"], new string('a', 299) },
    };

    // The answer's size cap: exactly MaxAnswerBytes is read; one byte more is refused, whether its length is declared or not.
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
}

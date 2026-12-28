using System.Net;
using System.Text.Json.Nodes;
using Aml.Core.Search;
using Aml.Infra.GoogleCloud;
using Aml.Infra.Search.Gemini;
using static Aml.Tests.Unit.Search.GeminiStandIn;

namespace Aml.Tests.Unit.Search;

[Unit(typeof(GeminiWebSearch))]
public class GeminiWebSearchTests
{
    private static readonly int[] FirstChunk = [0];

    [Fact]
    public async Task One_request_carries_the_query_alone_and_the_key_only_in_its_header()
    {
        var fake = new Gemini(() => Json(Answer([(Redirect + "a", "news.example.test")])), (_, _) => Task.FromResult(Moved("https://news.example.test/a")));

        var answer = await SearchOver(fake).SearchAsync(Query, 10, TestContext.Current.CancellationToken);

        Assert.Equal("<div>suggestions</div>", answer.SearchSuggestions);
        Assert.Equal(["1|https://news.example.test/a|news.example.test||"], answer.Results.Select(Row));
        Assert.Equal(2, fake.Requests.Count);
        var api = fake.Requests.ElementAt(0);
        Assert.Equal(("POST", "https://gemini.example.test/v1beta/models/test-model:generateContent"), (api.Method, api.Url));
        Assert.Equal([$"x-goog-api-key: {Key}", "Accept: application/json", "Content-Type: application/json; charset=utf-8"], api.Headers);
        var expected = JsonNode.Parse("""{"contents":[{"parts":[{"text":""}]}],"tools":[{"google_search":{}}]}""")!;
        expected["contents"]![0]!["parts"]![0]!["text"] = Query;
        Assert.True(JsonNode.DeepEquals(expected, JsonNode.Parse(api.Body)), api.Body);
        Assert.Contains("王大明", api.Body, StringComparison.Ordinal);
        Assert.DoesNotContain(Key, api.Url, StringComparison.Ordinal);
        var hop = fake.Requests.ElementAt(1);
        Assert.Equal(("GET", Redirect + "a", 0, ""), (hop.Method, hop.Url, hop.Headers.Count, hop.Body));
    }

    public static TheoryData<string, string, int, string[]> Shapes => new()
    {
        {
            "sources with segments", Answer([("https://a.example.test/1", "A"), ("https://b.example.test/2", "B")], [("甲事", [0]), ("乙事", [0, 1])]), 10,
            ["1|https://a.example.test/1|A|甲事 乙事|", "2|https://b.example.test/2|B|乙事|"]
        },
        { "no grounding metadata, ended STOP", """{"candidates":[{"content":{"parts":[{"text":"x"}]},"finishReason":"STOP"}]}""", 10, [] },
        { "metadata without chunks, ended MAX_TOKENS", """{"candidates":[{"finishReason":"MAX_TOKENS","groundingMetadata":{"webSearchQueries":["q"]}}]}""", 10, [] },
        {
            "more chunks than count", Answer([("https://a.example.test/1", "A"), ("https://b.example.test/2", "B"), ("https://c.example.test/3", "C")]), 2,
            ["1|https://a.example.test/1|A||", "2|https://b.example.test/2|B||"]
        },
        { "chunk without uri", Answer([(null, "A"), ("https://b.example.test/2", "B")]), 10, ["1||A||", "2|https://b.example.test/2|B||"] },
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
        var fake = new Gemini(() => Json(answer));

        var results = (await SearchOver(fake).SearchAsync(Query, count, TestContext.Current.CancellationToken)).Results;

        Assert.True(expected.SequenceEqual(results.Select(Row)), $"{shape}: {string.Join(" / ", results.Select(Row))}");
        Assert.Single(fake.Requests);
    }

    public static TheoryData<string, string[], string> Snippets => new()
    {
        { "two segments joined and cut", [new string('長', 200), new string('句', 200)], new string('長', 200) + " " + new string('句', 99) },
        { "exactly 300", [new string('a', 300)], new string('a', 300) },
        { "a surrogate pair at 300 and 301", [new string('a', 299) + "𠀋b"], new string('a', 299) },
    };

    [Theory]
    [MemberData(nameof(Snippets))]
    public async Task A_snippet_is_cut_at_300_characters(string cell, string[] segments, string expected)
    {
        var fake = new Gemini(() => Json(Answer([("https://a.example.test/1", "A")], [.. segments.Select(s => (s, FirstChunk))])));

        var result = Assert.Single((await SearchOver(fake).SearchAsync(Query, 10, TestContext.Current.CancellationToken)).Results);

        Assert.True(expected == result.Snippet, $"{cell}: {result.Snippet?.Length}");
    }

    [Theory]
    [InlineData(400, "{\"error\":{\"status\":\"INVALID_ARGUMENT\"}}", "Gemini refused the query with 400.")]
    [InlineData(400, "{\"error\":{\"status\":\"FAILED_PRECONDITION\"}}", "Gemini refused this host's request with 400 (FAILED_PRECONDITION).")]
    [InlineData(400, """{"error":{"status":"INVALID_ARGUMENT","details":[{"@type":"type.googleapis.com/google.rpc.ErrorInfo","reason":"API_KEY_INVALID","domain":"googleapis.com"}]}}""",
        "Gemini refused this host's request with 400 (API_KEY_INVALID).")]
    [InlineData(400, "{\"error\":{\"status\":\"FAILED PRECONDITION <b>\"}}", "Gemini answered 400 with an error it could not classify (?).")]
    [InlineData(400, "not json", "Gemini answered 400 with an error it could not classify (none readable).")]
    [InlineData(401, "{\"error\":{\"status\":\"UNAUTHENTICATED\"}}", "Gemini refused this host's request with 401.")]
    public async Task A_refusal_names_its_status_and_whose_it_is(int status, string body, string message)
    {
        var e = await Assert.ThrowsAnyAsync<Exception>(() => SearchOver(new Gemini(() => Json(body, (HttpStatusCode)status))).SearchAsync(Query, 10, TestContext.Current.CancellationToken));

        Assert.Equal(message, e.Message);
    }

    [Fact]
    public async Task An_answer_that_does_not_parse_is_unavailable_and_its_text_is_quoted_nowhere()
    {
        var e = await Assert.ThrowsAsync<WebSearchUnavailableException>(() => SearchOver(new Gemini(() => Json("{\"candidates\": falsQZ7}"))).SearchAsync(Query, 10, TestContext.Current.CancellationToken));

        Assert.Equal(("Gemini's answer is not JSON.", null), (e.Message, e.InnerException));
        Assert.DoesNotContain("falsQZ", e.ToString(), StringComparison.Ordinal);
    }

    private sealed class Tokens : IGoogleTokens
    {
        public Task<string> AccessAsync(CancellationToken ct) => Task.FromResult("ya29.x");
        public Task<string> IdentityAsync(string audience, CancellationToken ct) => throw new NotSupportedException();
    }

    [Theory]
    [InlineData("asia-east1", "https://asia-east1-aiplatform.googleapis.com/v1/projects/p-1/locations/asia-east1/publishers/google/models/m-1.5:generateContent")]
    [InlineData("global", "https://aiplatform.googleapis.com/v1/projects/p-1/locations/global/publishers/google/models/m-1.5:generateContent")]
    [InlineData("us", "https://aiplatform.us.rep.googleapis.com/v1/projects/p-1/locations/us/publishers/google/models/m-1.5:generateContent")]
    [InlineData("eu", "https://aiplatform.eu.rep.googleapis.com/v1/projects/p-1/locations/eu/publishers/google/models/m-1.5:generateContent")]
    public async Task On_vertex_the_query_alone_is_sent_with_the_host_s_token(string location, string url)
    {
        var fake = new Gemini(() => new HttpResponseMessage(HttpStatusCode.OK), (asked, _) => Task.FromResult(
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
        Assert.Empty(fake.Requests.ElementAt(1).Headers);
    }
}

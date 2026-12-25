using System.Net;
using System.Text;
using System.Text.Json.Nodes;
using Aml.Core.PublicTextReading.Pages;
using Aml.Core.Search;
using Aml.Infra.PublicTextReading.Web.Fetch;
using Aml.Infra.Search.Platform;
using Aml.Services.Search;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Aml.Tests.E2E.Search;

/// <summary>
/// searchWeb on the platform's host (platform-contract.md): the query and the count asked of the platform's provider, its
/// results judged by the platform's allowlist, each URL and title cut, no snippet, then the kept pages as they settle; the
/// validation rows; the provider's absence, unavailability and refusal as their problems; nothing of a query in a log or a
/// problem; and the bank host with Platform:Url composing the platform's client and no provider of its own. Invented queries;
/// the provider and the web are fakes.
/// </summary>
[EndToEnd(typeof(SearchService), typeof(GroundingSearch))]
public sealed class PlatformSearchApiTests
{
    private const string Name = "司徒標記";
    private const string Query = $"\"{Name}\" (詐欺 OR 洗錢 OR 貪污 OR 賄賂 OR 背信)";

    /// <summary>Records what it is asked and answers it, or throws what it is given; with <paramref name="wait"/>, first waits on
    /// it with the call's cancellation.</summary>
    private sealed class FakeProvider(Func<WebSearchAnswer> answer, Func<CancellationToken, Task>? wait = null) : IWebSearch
    {
        public System.Collections.Concurrent.ConcurrentQueue<(string Query, int Count)> Asked { get; } = new();
        public string Provider => "fake";

        public async Task<WebSearchAnswer> SearchAsync(string query, int count, CancellationToken ct)
        {
            Asked.Enqueue((query, count));
            if (wait is not null) await wait(ct);
            return answer();
        }
    }

    private static StringContent Json(string body, string mediaType = "application/json") => new(body, Encoding.UTF8, mediaType);

    private static PlatformHost Platform(IWebSearch? provider, ILoggerProvider? log = null, params (string Key, string Value)[] settings) =>
        new(s =>
        {
            s.AddSingleton(new PoliteFetcher("test-agent", TimeSpan.Zero, WebStub.Dns(), CloudRoles.Web(() => (HttpStatusCode.OK, "text/html", Encoding.UTF8.GetBytes(Article))), TimeProvider.System));
            if (provider is not null) s.AddSingleton(provider);
            if (log is not null) s.AddSingleton(log);
        }, log is null ? "Warning" : "Trace", "Development", [("Search:AllowedHosts:0", "news.example.test"), .. settings]);

    private const string Article = "<html><body><article><h1>詐欺案起訴</h1><p>被告張文華涉嫌詐欺，遭臺北地檢署提起公訴。</p></article></body></html>";

    private static async Task<List<JsonNode>> LinesAsync(HttpResponseMessage answer, CancellationToken ct) =>
        [.. (await answer.Content.ReadAsStringAsync(ct)).Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(l => JsonNode.Parse(l)!)];

    // One call: the head line names the kept page before it is waited for; then its line, without the text unless asked for, and
    // the last line. The page is a transient one.
    [Theory]
    [InlineData("", false)]
    [InlineData(",\"includeText\":false", false)]
    [InlineData(",\"includeText\":true", true)]
    public async Task A_kept_page_is_read_here_and_comes_in_the_search_s_own_answer(string includeText, bool text)
    {
        var ct = TestContext.Current.CancellationToken;
        const string url = "https://news.example.test/s/1";
        var pageId = PageId.Of(url).ToString();
        await using var host = Platform(new FakeProvider(() => new WebSearchAnswer([new(1, url, "標題", null)])));
        using var client = host.CreateClient();

        using var answer = await client.PostAsync("/v1/searches", Json($$"""{"query":"{{Name}}","count":10,"waitSeconds":60{{includeText}}}"""), ct);

        var lines = (await LinesAsync(answer, ct)).Where(l => l["waiting"] is null).ToList();
        Assert.Equal((3, pageId, "KEPT"), (lines.Count, (string?)lines[0]["results"]![0]!["pageId"], (string?)lines[0]["results"]![0]!["outcome"]));
        var document = lines[1]["document"]!;
        Assert.Equal((pageId, "READ", "張文華", text), ((string?)lines[1]["pageId"], (string?)document["status"], (string?)document["persons"]![0]!["name"], document["text"] is not null));
        Assert.True((bool)lines[2]["complete"]!);
        await using var db = new Microsoft.Data.Sqlite.SqliteConnection(host.ConnectionString);
        Assert.Equal(1, await Dapper.SqlMapper.ExecuteScalarAsync<long>(db, "SELECT SUM(transient) FROM web_page"));
        Microsoft.Data.Sqlite.SqliteConnection.ClearPool(db);
    }

    // The bank's way of asking: the results alone, at once and whatever wait is asked, no page read for a caller that wants none here.
    [Theory]
    [InlineData("/v1/searches", """{"query":"q","count":10,"waitSeconds":60}""", "results")]
    [InlineData("/v1/documents", """{"urls":["https://news.example.test/s/1"],"waitSeconds":60}""", "pages")]
    public async Task A_caller_that_accepts_json_alone_is_answered_the_head_line_and_nothing_after_it(string path, string body, string field)
    {
        var ct = TestContext.Current.CancellationToken;
        await using var host = Platform(new FakeProvider(() => new WebSearchAnswer([new(1, "https://news.example.test/s/1", "標題", null)])));
        using var client = host.CreateClient();
        using var request = new HttpRequestMessage(HttpMethod.Post, path) { Content = Json(body), Headers = { Accept = { new("application/json") } } };

        using var answer = await client.SendAsync(request, ct);

        Assert.Equal("application/json", answer.Content.Headers.ContentType?.MediaType);
        Assert.Single(Assert.Single(await LinesAsync(answer, ct))[field]!.AsArray());
    }

    [Fact]
    public async Task A_query_is_asked_of_the_platform_s_provider_and_its_results_answered_with_nothing_of_it_logged()
    {
        var ct = TestContext.Current.CancellationToken;
        var longUrl = "https://news.example.test/" + new string('a', 3000);
        var provider = new FakeProvider(() => new WebSearchAnswer(
            [new(1, "https://blog.example.org/s/1", "標題", "摘要"), new(2, null, null, null, PageProblems.Unreachable), new(3, longUrl, new string('題', 301), null)], "<div></div>"));
        var log = new EveryLog();
        await using var host = Platform(provider, log);
        using var client = host.CreateClient();

        using var answer = await client.PostAsync("/v1/searches", Json($$"""{"query":"{{Query.Replace("\"", "\\\"", StringComparison.Ordinal)}}","count":10}"""), ct);

        Assert.Equal((HttpStatusCode.OK, "no-store"), (answer.StatusCode, answer.Headers.CacheControl?.ToString()));
        var expected = JsonNode.Parse($$"""
            [{"schemaVersion":1,"results":[{"rank":1,"outcome":"NOT_ALLOWED","url":"https://blog.example.org/s/1","title":"標題"},{"rank":2,"outcome":"LINK_UNRESOLVED","unresolved":"UNREACHABLE"},
              {"rank":3,"outcome":"URL_REFUSED","url":"{{longUrl[..2049]}}","title":"{{new string('題', 300)}}"}],"allowedHosts":["news.example.test"],"searchSuggestions":"<div></div>"},
             {"schemaVersion":2,"end":true,"complete":true,"pending":[]}]
            """);
        var lines = new JsonArray([.. await LinesAsync(answer, ct)]);
        Assert.True(JsonNode.DeepEquals(expected, lines), lines.ToJsonString());
        Assert.Equal([(Query, 10)], provider.Asked);

        // A body a parser stops on inside the query: the answer is fixed and quotes nothing of it.
        using var malformed = await client.PostAsync("/v1/searches", Json($$"""{"query":"{{Name}}\☃","count":10}"""), ct);
        var problem = await malformed.Content.ReadAsStringAsync(ct);
        Assert.Equal((HttpStatusCode.BadRequest, "MALFORMED"), (malformed.StatusCode, (string?)JsonNode.Parse(problem)!["errors"]![0]!["problem"]));
        Assert.DoesNotContain(Name, problem, StringComparison.Ordinal);

        string[] request = [Name, "\\u53F8", "\\u53f8", "☃", "詐欺 OR"];
        Assert.DoesNotContain(log.Entries, e => request.Any(r => e.Contains(r, StringComparison.Ordinal)));
    }

    [Theory]
    [InlineData("null", """[{"parameter":"query","problem":"MISSING"},{"parameter":"count","problem":"MISSING"}]""")]
    [InlineData("{}", """[{"parameter":"query","problem":"MISSING"},{"parameter":"count","problem":"MISSING"}]""")]
    [InlineData("""{"query":" ","count":10}""", """[{"parameter":"query","problem":"MISSING"}]""")]
    [InlineData("""{"query":"{501}","count":10}""", """[{"parameter":"query","problem":"SIZE"}]""")]
    [InlineData("""{"query":"{500}","count":10}""", null)]
    [InlineData("""{"query":"q"}""", """[{"parameter":"count","problem":"MISSING"}]""")]
    [InlineData("""{"query":"q","count":0}""", """[{"parameter":"count","problem":"RANGE"}]""")]
    [InlineData("""{"query":"q","count":11}""", """[{"parameter":"count","problem":"RANGE"}]""")]
    [InlineData("""{"query":"q","count":1}""", null)]
    [InlineData("""{"query":7,"count":10}""", """[{"parameter":"body","problem":"MALFORMED"}]""")]
    [InlineData("""{"query":"q","count":1.5}""", """[{"parameter":"body","problem":"MALFORMED"}]""")]
    [InlineData("""{"query":"q","count":10,"caseId":"c-1"}""", """[{"parameter":"body","problem":"UNKNOWN_FIELD"}]""")]
    [InlineData("""{"query":"q","count":10,"waitSeconds":301}""", """[{"parameter":"waitSeconds","problem":"RANGE"}]""")]
    public async Task A_request_that_cannot_be_searched_is_invalid_and_the_provider_is_not_asked(string body, string? errors)
    {
        var ct = TestContext.Current.CancellationToken;
        var provider = new FakeProvider(() => new WebSearchAnswer([]));
        await using var host = Platform(provider);
        using var client = host.CreateClient();
        // The longest query the platform takes (500 characters, the contract's), and one character over it.
        body = body.Replace("{501}", new string('字', 501), StringComparison.Ordinal).Replace("{500}", new string('字', 500), StringComparison.Ordinal);

        using var answer = await client.PostAsync("/v1/searches", Json(body), ct);

        if (errors is null)
        {
            Assert.Equal((HttpStatusCode.OK, 1), (answer.StatusCode, provider.Asked.Count));
            return;
        }
        Assert.Equal(HttpStatusCode.BadRequest, answer.StatusCode);
        var problem = JsonNode.Parse(await answer.Content.ReadAsStringAsync(ct))!;
        Assert.Equal("/api/v1/codes/INVALID_REQUEST", (string?)problem["type"]);
        Assert.True(JsonNode.DeepEquals(JsonNode.Parse(errors), problem["errors"]), problem["errors"]!.ToJsonString());
        Assert.Empty(provider.Asked);
    }

    /// <param name="provider">none: no provider on the platform; unavailable, rejected, fault: the provider throws so; json: it answers.</param>
    /// <param name="body">ok: a valid request; malformed: a body that does not parse (not read without a provider).</param>
    [Theory]
    [InlineData("none", "ok", "application/json", HttpStatusCode.NotImplemented, "/api/v1/codes/SEARCH_NOT_CONFIGURED")]
    [InlineData("none", "malformed", "application/json", HttpStatusCode.NotImplemented, "/api/v1/codes/SEARCH_NOT_CONFIGURED")]
    [InlineData("unavailable", "ok", "application/json", HttpStatusCode.ServiceUnavailable, "/api/v1/codes/SEARCH_UNAVAILABLE")]
    [InlineData("rejected", "ok", "application/json", HttpStatusCode.UnprocessableEntity, "/api/v1/codes/SEARCH_REJECTED")]
    [InlineData("fault", "ok", "application/json", HttpStatusCode.FailedDependency, "/api/v1/codes/SEARCH_PROVIDER_FAULT")]
    [InlineData("json", "ok", "text/plain", HttpStatusCode.UnsupportedMediaType, "/api/v1/codes/HTTP_ERROR")]
    public async Task The_provider_s_absence_unavailability_and_refusal_are_their_problems(string provider, string body, string mediaType, HttpStatusCode status, string type)
    {
        var ct = TestContext.Current.CancellationToken;
        IWebSearch? search = provider switch
        {
            "unavailable" => new FakeProvider(() => throw new WebSearchUnavailableException($"Gemini answered 503 for {Name}.")),
            "rejected" => new FakeProvider(() => throw new WebSearchRejectedException($"Gemini blocked {Name}.")),
            "fault" => new FakeProvider(() => throw new WebSearchProviderFaultException($"Gemini refused this host's request with 403 for {Name}.")),
            "json" => new FakeProvider(() => new WebSearchAnswer([])),
            _ => null,
        };
        await using var host = Platform(search);
        using var client = host.CreateClient();

        using var answer = await client.PostAsync("/v1/searches", Json(body == "ok" ? $$"""{"query":"{{Name}}","count":10}""" : $$"""{"query":"{{Name}}\☃""", mediaType), ct);

        var problem = await answer.Content.ReadAsStringAsync(ct);
        // The title is the code's name, from the codes the platform composes (the shared kernel's and the search's).
        var title = Aml.Core.SharedKernel.ProblemCodes.All.Concat(WebSearchCodes.All).Single(e => "/api/v1/codes/" + e.Code == type).Name;
        Assert.Equal((status, type, title), (answer.StatusCode, (string?)JsonNode.Parse(problem)!["type"], (string?)JsonNode.Parse(problem)!["title"]));
        Assert.DoesNotContain(Name, problem, StringComparison.Ordinal);
    }

    // A provider's title or link with white space around it, through Gemini on the platform to the bank's client: trimmed where
    // the result is made, so the platform's 300-character cut never leaves a blank title the client would refuse; a link
    // blank after trimming is no URL. The API answer comes from memory.
    [Fact]
    public async Task White_space_around_a_provider_s_title_or_link_reaches_the_bank_trimmed()
    {
        var ct = TestContext.Current.CancellationToken;
        var answer = $$$"""{"candidates":[{"finishReason":"STOP","groundingMetadata":{"groundingChunks":[{"web":{"uri":" https://news.example.test/s/1 ","title":"{{{new string(' ', 300)}}}標題"}},{"web":{"uri":"  ","title":"　"}}]}}]}""";
        var api = new PlatformStub(_ => new HttpResponseMessage(HttpStatusCode.OK) { Content = Json(answer) });
        var gemini = new Aml.Infra.Search.Gemini.GeminiWebSearch(PlatformStub.Client(api), new("test-key", "test-model", new Uri("https://gemini.example.test/"), TimeSpan.FromSeconds(10)),
            WebStub.Dns(), TimeProvider.System);
        await using var host = Platform(gemini);
        var bank = new PlatformSearch(host.CreateClient(), PlatformSearch.Contract, TimeSpan.FromSeconds(30), TimeProvider.System);

        var results = (await bank.SearchAsync(Query, 10, ct)).Results;

        const string url = "https://news.example.test/s/1";
        Assert.Equal([new FoundResult(1, url, "標題", null, SearchResultOutcome.Kept, PageId.Of(url)), new FoundResult(2, null, null, null, SearchResultOutcome.UrlRefused)], results);
    }

    // The bank host with Platform:Url asks the platform (PlatformSearch) and composes no provider of its own: a
    // Search:Provider that stops the one-application start is not read there, as the stage and news model settings are not.
    [Fact]
    public async Task With_a_platform_the_bank_host_searches_through_it_and_reads_no_provider_setting()
    {
        await using var bank = new ApiHost();
        await using var oneApplication = bank.WithWebHostBuilder(b => b.UseSetting("Search:Provider", "another"));
        await using var split = bank.WithWebHostBuilder(b =>
        {
            b.UseSetting("Platform:Url", "http://platform.test");
            b.UseSetting("Search:Provider", "another");
        });

        Assert.Equal("Search:Provider names an unknown provider; those built are \"gemini\" and \"vertex\".",
            Assert.Throws<InvalidOperationException>(() => oneApplication.Services).Message);
        Assert.IsType<PlatformSearch>(Assert.Single(split.Services.GetServices<IGroundingSearch>()));
        Assert.Empty(split.Services.GetServices<IWebSearch>());
        Assert.True(split.Services.GetRequiredService<SearchService>().Configured);
    }
}

using System.Net;
using System.Text;
using System.Text.Json.Nodes;
using Aml.Core.PublicTextReading.Documents;
using Aml.Core.Search;
using Aml.Infra.PublicTextReading.Web.Fetch;
using Aml.Infra.Search.Platform;
using Aml.Services.Search;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Aml.Tests.E2E.Search;

[EndToEnd(typeof(SearchService), typeof(GroundingSearch))]
public sealed class PlatformSearchApiTests
{
    private const string Name = "司徒標記";
    private const string Query = $"\"{Name}\" (詐欺 OR 洗錢 OR 貪污 OR 賄賂 OR 背信)";

    private sealed class FakeProvider(Func<WebSearchAnswer> answer) : IWebSearch
    {
        public System.Collections.Concurrent.ConcurrentQueue<(string Query, int Count)> Asked { get; } = new();
        public string Provider => "fake";

        public Task<WebSearchAnswer> SearchAsync(string query, int count, CancellationToken ct)
        {
            Asked.Enqueue((query, count));
            return Task.FromResult(answer());
        }
    }

    private static StringContent Json(string body, string mediaType = "application/json") => new(body, Encoding.UTF8, mediaType);

    private static PlatformHost Platform(IWebSearch? provider, ILoggerProvider? log = null) =>
        new(s =>
        {
            s.AddSingleton(new PoliteFetcher("test-agent", TimeSpan.Zero, WebStub.Dns(), CloudRoles.Web(() => (HttpStatusCode.OK, "text/html", Encoding.UTF8.GetBytes(Article))), TimeProvider.System));
            if (provider is not null) s.AddSingleton(provider);
            if (log is not null) s.AddSingleton(log);
        }, log is null ? "Warning" : "Trace", "Development", ("Search:AllowedHosts:0", "news.example.test"));

    private const string Article = "<html><body><article><h1>詐欺案起訴</h1><p>被告張文華涉嫌詐欺，遭臺北地檢署提起公訴。</p></article></body></html>";

    private static async Task<List<JsonNode>> LinesAsync(HttpResponseMessage answer, CancellationToken ct) =>
        [.. (await answer.Content.ReadAsStringAsync(ct)).Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(l => JsonNode.Parse(l)!)];

    [Theory]
    [InlineData("", false)]
    [InlineData(",\"includeText\":true", true)]
    public async Task A_kept_document_is_read_here_and_comes_in_the_search_s_own_answer(string includeText, bool text)
    {
        var ct = TestContext.Current.CancellationToken;
        const string url = "https://news.example.test/s/1";
        var documentId = DocumentId.Of(url).ToString();
        await using var host = Platform(new FakeProvider(() => new WebSearchAnswer([new(1, url, "標題", null)])));
        using var client = host.CreateClient();

        using var answer = await client.PostAsync("/v1/searches", Json($$"""{"query":"{{Name}}","count":10,"waitSeconds":60{{includeText}}}"""), ct);

        var lines = (await LinesAsync(answer, ct)).Where(l => l["waiting"] is null).ToList();
        Assert.Equal((3, documentId, "ALLOWED"), (lines.Count, (string?)lines[0]["results"]![0]!["documentId"], (string?)lines[0]["results"]![0]!["outcome"]));
        var document = lines[1]["document"]!;
        Assert.Equal((documentId, "READ", "張文華", text), ((string?)lines[1]["documentId"], (string?)document["status"], (string?)document["persons"]![0]!["name"], document["text"] is not null));
        Assert.True((bool)lines[2]["complete"]!);
        await using var db = new Microsoft.Data.Sqlite.SqliteConnection(host.ConnectionString);
        Assert.Equal(1, await Dapper.SqlMapper.ExecuteScalarAsync<long>(db, "SELECT SUM(transient) FROM document"));
        Microsoft.Data.Sqlite.SqliteConnection.ClearPool(db);
    }

    [Theory]
    [InlineData("/v1/searches", """{"query":"q","count":10,"waitSeconds":60}""", "results")]
    [InlineData("/v1/documents", """{"urls":["https://news.example.test/s/1"],"waitSeconds":60}""", "documents")]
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
            [new(1, "https://blog.example.org/s/1", "標題"), new(2, null, null, DocumentProblems.Unreachable), new(3, longUrl, new string('題', 301))], "<div></div>"));
        var log = new EveryLog();
        await using var host = Platform(provider, log);
        using var client = host.CreateClient();

        using var answer = await client.PostAsync("/v1/searches", Json($$"""{"query":"{{Query.Replace("\"", "\\\"", StringComparison.Ordinal)}}","count":10}"""), ct);

        Assert.Equal((HttpStatusCode.OK, "no-store"), (answer.StatusCode, answer.Headers.CacheControl?.ToString()));
        var expected = JsonNode.Parse($$"""
            [{"results":[{"rank":1,"outcome":"NOT_ALLOWED","url":"https://blog.example.org/s/1","title":"標題"},{"rank":2,"outcome":"LINK_UNRESOLVED","unresolved":"UNREACHABLE"},
              {"rank":3,"outcome":"URL_REFUSED","url":"{{longUrl[..2049]}}","title":"{{new string('題', 300)}}"}],"allowedHosts":["news.example.test"],"searchSuggestions":"<div></div>"},
             {"end":true,"complete":true,"pending":[]}]
            """);
        var lines = new JsonArray([.. await LinesAsync(answer, ct)]);
        Assert.True(JsonNode.DeepEquals(expected, lines), lines.ToJsonString());
        Assert.Equal([(Query, 10)], provider.Asked);

        await AssertMalformedAsync(client, ct);
        string[] request = [Name, "\\u53F8", "\\u53f8", "☃", "詐欺 OR"];
        Assert.DoesNotContain(log.Entries, e => request.Any(r => e.Contains(r, StringComparison.Ordinal)));
    }

    private static async Task AssertMalformedAsync(HttpClient client, CancellationToken ct)
    {
        using var malformed = await client.PostAsync("/v1/searches", Json($$"""{"query":"{{Name}}\☃","count":10}"""), ct);
        var problem = await malformed.Content.ReadAsStringAsync(ct);
        Assert.Equal((HttpStatusCode.BadRequest, "MALFORMED"), (malformed.StatusCode, (string?)JsonNode.Parse(problem)!["errors"]![0]!["problem"]));
        Assert.DoesNotContain(Name, problem, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("null", """[{"parameter":"query","problem":"MISSING"},{"parameter":"count","problem":"MISSING"}]""")]
    [InlineData("""{"query":" ","count":10}""", """[{"parameter":"query","problem":"MISSING"}]""")]
    [InlineData("""{"query":"{501}","count":10}""", """[{"parameter":"query","problem":"SIZE"}]""")]
    [InlineData("""{"query":"{500}","count":10}""", null)]
    [InlineData("""{"query":"q","count":0}""", """[{"parameter":"count","problem":"RANGE"}]""")]
    [InlineData("""{"query":"q","count":11}""", """[{"parameter":"count","problem":"RANGE"}]""")]
    [InlineData("""{"query":7,"count":10}""", """[{"parameter":"body","problem":"MALFORMED"}]""")]
    [InlineData("""{"query":"q","count":10,"caseId":"c-1"}""", """[{"parameter":"body","problem":"UNKNOWN_FIELD"}]""")]
    [InlineData("""{"query":"q","count":10,"waitSeconds":301}""", """[{"parameter":"waitSeconds","problem":"RANGE"}]""")]
    public async Task A_request_that_cannot_be_searched_is_invalid_and_the_provider_is_not_asked(string body, string? errors)
    {
        var ct = TestContext.Current.CancellationToken;
        var provider = new FakeProvider(() => new WebSearchAnswer([]));
        await using var host = Platform(provider);
        using var client = host.CreateClient();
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

    [Theory]
    [InlineData("none", "ok", "application/json", HttpStatusCode.NotImplemented, "/api/v1/codes/SEARCH_NOT_CONFIGURED")]
    [InlineData("none", "malformed", "application/json", HttpStatusCode.NotImplemented, "/api/v1/codes/SEARCH_NOT_CONFIGURED")]
    [InlineData("unavailable", "ok", "application/json", HttpStatusCode.ServiceUnavailable, "/api/v1/codes/SEARCH_UNAVAILABLE")]
    [InlineData("quota", "ok", "application/json", HttpStatusCode.TooManyRequests, "/api/v1/codes/SEARCH_QUOTA_SPENT")]
    [InlineData("rejected", "ok", "application/json", HttpStatusCode.UnprocessableEntity, "/api/v1/codes/SEARCH_REJECTED")]
    [InlineData("fault", "ok", "application/json", HttpStatusCode.FailedDependency, "/api/v1/codes/SEARCH_PROVIDER_FAULT")]
    [InlineData("json", "ok", "text/plain", HttpStatusCode.UnsupportedMediaType, "/api/v1/codes/HTTP_ERROR")]
    public async Task The_provider_s_absence_unavailability_and_refusal_are_their_problems(string provider, string body, string mediaType, HttpStatusCode status, string type)
    {
        var ct = TestContext.Current.CancellationToken;
        IWebSearch? search = provider switch
        {
            "unavailable" => new FakeProvider(() => throw new WebSearchUnavailableException($"Gemini answered 503 for {Name}.")),
            "quota" => new FakeProvider(() => throw new WebSearchQuotaSpentException($"Gemini answered 429 for {Name}.", null)),
            "rejected" => new FakeProvider(() => throw new WebSearchRejectedException($"Gemini blocked {Name}.")),
            "fault" => new FakeProvider(() => throw new WebSearchProviderFaultException($"Gemini refused this host's request with 403 for {Name}.")),
            "json" => new FakeProvider(() => new WebSearchAnswer([])),
            _ => null,
        };
        await using var host = Platform(search);
        using var client = host.CreateClient();

        using var answer = await client.PostAsync("/v1/searches", Json(body == "ok" ? $$"""{"query":"{{Name}}","count":10}""" : $$"""{"query":"{{Name}}\☃""", mediaType), ct);

        var problem = await answer.Content.ReadAsStringAsync(ct);
        var title = Aml.Core.SharedKernel.Codes.SharedCodes.Table.All.Values.Concat(WebSearchCodes.Table.All.Values).Single(e => "/api/v1/codes/" + e.Code == type).Name;
        Assert.Null(answer.Headers.RetryAfter);
        Assert.Equal((status, type, title), (answer.StatusCode, (string?)JsonNode.Parse(problem)!["type"], (string?)JsonNode.Parse(problem)!["title"]));
        Assert.DoesNotContain(Name, problem, StringComparison.Ordinal);
    }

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
        Assert.NotNull(split.Services.GetService<Aml.Services.Cases.CaseJobs.CaseSearchJob>());
    }
}

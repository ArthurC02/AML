using System.Net;
using Aml.Core.PublicTextReading.Pages;
using Aml.Core.Search;
using Aml.Core.SharedKernel;
using Aml.Infra.Platform;

namespace Aml.Tests.Unit.Platform;

/// <summary>
/// The bank side's client of searchWeb (platform-contract.md): only the query and the count in the body of POST /v1/searches;
/// every answer checked before use, a missing, unknown or out-of-bounds value refusing the whole answer; the errors mapped as
/// the other operations' (unavailable retried, a refusal a defect), and the platform's provider fault as the provider's own.
/// Invented queries.
/// </summary>
public class PlatformWebSearchTests
{
    private const string Query = "\"司徒標記\" (詐欺 OR 洗錢)";
    private static readonly DateTimeOffset T0 = new(2026, 12, 8, 0, 0, 0, TimeSpan.Zero);

    private static PlatformWebSearch Client(PlatformStub platform, Action<int?, TimeSpan>? observe = null) =>
        new(PlatformStub.Client(platform), TimeSpan.FromSeconds(120), new ManualTimeProvider(T0), observe);

    private const string Two = """{"schemaVersion":1,"results":[{"rank":1,"url":"https://news.example.test/a","title":"標題"},{"rank":2,"unresolved":"HTTP_STATUS:404"}],"searchSuggestions":"<div></div>"}""";

    private static Task<WebSearchAnswer> Search(string answer, int count = 10) =>
        Client(PlatformStub.Replying(HttpStatusCode.OK, answer)).SearchAsync(Query, count, TestContext.Current.CancellationToken);

    [Fact]
    public async Task SearchWeb_posts_only_the_query_and_the_count_and_the_answer_is_the_results_without_a_snippet()
    {
        var observed = new List<int?>();
        var platform = PlatformStub.Replying(HttpStatusCode.OK, Two);

        var answer = await Client(platform, (status, _) => observed.Add(status)).SearchAsync(Query, 10, TestContext.Current.CancellationToken);

        var (request, body) = Assert.Single(platform.Sent);
        Assert.Equal((HttpMethod.Post, "http://platform.test/v1/searches"), (request.Method, request.RequestUri!.AbsoluteUri));
        Assert.Equal($$"""{"query":"{{Query.Replace("\"", "\\\"", StringComparison.Ordinal)}}","count":10}""", body);
        Assert.Equal(["Accept"], request.Headers.Select(h => h.Key));
        Assert.Equal([new WebSearchResult(1, "https://news.example.test/a", "標題", null), new WebSearchResult(2, null, null, null, "HTTP_STATUS:404")], answer.Results);
        Assert.Equal("<div></div>", answer.SearchSuggestions);
        Assert.Equal([(int?)200], observed);
    }

    // The port's arguments, the same in both implementations (IWebSearch.Require): a query not blank and at most 500
    // characters, a count from 1 to 10; anything else is the caller's defect, nothing is sent, and the message holds no query.
    [Theory]
    [InlineData("platform", "q", 0, "count")]
    [InlineData("platform", "q", -1, "count")]
    [InlineData("platform", "q", 11, "count")]
    [InlineData("platform", "", 10, "query")]
    [InlineData("platform", " \t", 10, "query")]
    [InlineData("platform", "{501}", 10, "query")]
    [InlineData("platform", "{500}", 10, null)]
    [InlineData("platform", "q", 1, null)]
    [InlineData("gemini", "q", 0, "count")]
    [InlineData("gemini", "q", 11, "count")]
    [InlineData("gemini", " ", 10, "query")]
    [InlineData("gemini", "{501}", 10, "query")]
    [InlineData("gemini", "{500}", 10, null)]
    [InlineData("gemini", "q", 1, null)]
    public async Task Arguments_outside_the_port_s_bounds_are_the_caller_s_defect_and_send_nothing(string implementation, string query, int count, string? refused)
    {
        query = query switch { "{501}" => new string('字', 501), "{500}" => new string('字', 500), _ => query };
        var stub = PlatformStub.Replying(HttpStatusCode.ServiceUnavailable);
        IWebSearch search = implementation == "platform" ? Client(stub)
            : new Aml.Infra.Search.GeminiWebSearch(PlatformStub.Client(stub), new("test-key", "test-model", new Uri("https://gemini.example.test/"), TimeSpan.FromSeconds(10)),
                WebStub.Dns(), TimeProvider.System);

        var e = await Assert.ThrowsAnyAsync<Exception>(() => search.SearchAsync(query, count, TestContext.Current.CancellationToken));

        if (refused is null) Assert.Single(stub.Sent); // within bounds: sent (and answered 503)
        else
        {
            Assert.Equal(refused, Assert.IsAssignableFrom<ArgumentException>(e).ParamName);
            Assert.Empty(stub.Sent);
            if (query.Length >= 500) Assert.DoesNotContain(query[..10], e.ToString(), StringComparison.Ordinal);
        }
    }

    [Theory]
    // Another version, or none: not half-read.
    [InlineData("""{"schemaVersion":2,"results":[]}""", "schemaVersion 2")]
    [InlineData("""{"schemaVersion":0,"results":[]}""", "no valid schemaVersion")]
    [InlineData("""{"results":[]}""", "no valid schemaVersion")]
    [InlineData("""{"schemaVersion":"1","results":[]}""", "no valid schemaVersion")]
    // A field missing or null.
    [InlineData("""{"schemaVersion":1}""", "lacks a valid $.results")]
    [InlineData("""{"schemaVersion":1,"results":null}""", "lacks a valid $.results")]
    [InlineData("""{"schemaVersion":1,"results":[{"url":"https://news.example.test/a"}]}""", "lacks a valid $.results[0].rank")]
    [InlineData("""{"schemaVersion":1,"results":[{"rank":null}]}""", "lacks a valid $.results[0].rank")]
    [InlineData("""{"schemaVersion":1,"results":[null]}""", "no valid value at $.results[0]")]
    // A value of the wrong kind, a property the contract does not have, or one given twice.
    [InlineData("""{"schemaVersion":1,"results":[{"rank":"1"}]}""", "not the searchWeb JSON (at $.results[0].rank)")]
    [InlineData("""{"schemaVersion":1,"results":[{"rank":1,"url":7}]}""", "not the searchWeb JSON (at $.results[0].url)")]
    [InlineData("""{"schemaVersion":1,"results":{}}""", "not the searchWeb JSON")]
    [InlineData("""{"schemaVersion":1,"results":[{"rank":1,"snippet":"摘要"}]}""", "not the searchWeb JSON")]
    [InlineData("""{"schemaVersion":1,"results":[{"rank":1,"Url":"https://news.example.test/a"}]}""", "not the searchWeb JSON")]
    [InlineData("""{"schemaVersion":1,"results":[{"rank":1,"title":"a","title":"b"}]}""", "lacks a valid $.results[0].title")]
    // A value the provider cannot have given.
    [InlineData("""{"schemaVersion":1,"results":[{"rank":2}]}""", "no valid value at $.results[0].rank")]
    [InlineData("""{"schemaVersion":1,"results":[{"rank":1},{"rank":1}]}""", "no valid value at $.results[1].rank")]
    [InlineData("""{"schemaVersion":1,"results":[{"rank":1,"url":" "}]}""", "no valid value at $.results[0].url")]
    [InlineData("""{"schemaVersion":1,"results":[{"rank":1,"title":""}]}""", "no valid value at $.results[0].title")]
    [InlineData("""{"schemaVersion":1,"results":[{"rank":1,"url":"https://news.example.test/a","unresolved":"UNREACHABLE"}]}""", "no valid value at $.results[0].unresolved")]
    [InlineData("""{"schemaVersion":1,"results":[{"rank":1,"unresolved":"ROBOTS_DISALLOWED"}]}""", "no valid value at $.results[0].unresolved")]
    [InlineData("""{"schemaVersion":1,"results":[{"rank":1,"unresolved":"HTTP_STATUS:40"}]}""", "no valid value at $.results[0].unresolved")]
    [InlineData("""{"schemaVersion":1,"results":[{"rank":1,"unresolved":"HTTP_STATUS:4x4"}]}""", "no valid value at $.results[0].unresolved")]
    public async Task An_answer_that_is_not_the_contract_s_is_refused_whole(string answer, string message)
    {
        var e = await Assert.ThrowsAsync<InvalidDataException>(() => Search(answer));

        Assert.Contains(message, e.Message, StringComparison.Ordinal);
    }

    // The caps are the wire types' (SearchWebResponse): a URL to one character over the longest page URL, a title to 300, the
    // suggestions to 2 MiB, and no more results than asked for. At the cap the answer is taken; one over, it is refused.
    [Theory]
    [InlineData("url", 2049, true)]
    [InlineData("url", 2050, false)]
    [InlineData("title", 300, true)]
    [InlineData("title", 301, false)]
    [InlineData("searchSuggestions", 2 * 1024 * 1024, true)]
    [InlineData("searchSuggestions", 2 * 1024 * 1024 + 1, false)]
    public async Task A_value_over_its_cap_is_refused(string field, int length, bool taken)
    {
        var value = field == "url" ? "https://news.example.test/" + new string('a', length - "https://news.example.test/".Length) : new string('字', length);
        var answer = field == "searchSuggestions"
            ? $$"""{"schemaVersion":1,"results":[],"searchSuggestions":"{{value}}"}"""
            : $$"""{"schemaVersion":1,"results":[{"rank":1,"{{field}}":"{{value}}"}]}""";

        if (taken) Assert.NotNull(await Search(answer));
        else Assert.Contains("no valid value at $." + (field == "searchSuggestions" ? field : $"results[0].{field}"),
            (await Assert.ThrowsAsync<InvalidDataException>(() => Search(answer))).Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(2, true)]
    [InlineData(1, false)]
    public async Task More_results_than_asked_for_are_refused(int count, bool taken)
    {
        if (taken) Assert.Equal(2, (await Search(Two, count)).Results.Count);
        else Assert.Contains("no valid value at $.results", (await Assert.ThrowsAsync<InvalidDataException>(() => Search(Two, count))).Message, StringComparison.Ordinal);
    }

    // The failure classes of every platform call (PlatformCall): unavailable is retried by the SEARCH_WEB job, a refusal is a
    // defect dead-lettered at once; the platform's 503 SEARCH_UNAVAILABLE and 501 SEARCH_NOT_CONFIGURED are unavailable, its 422
    // SEARCH_REJECTED a refusal; its 424 SEARCH_PROVIDER_FAULT the provider's fault, as in the one-application mode, its body not
    // read; a 2xx other than 200 is not the contract's.
    [Theory]
    [InlineData(HttpStatusCode.ServiceUnavailable, typeof(PlatformUnavailableException), "The platform answered 503.")]
    [InlineData(HttpStatusCode.NotImplemented, typeof(PlatformUnavailableException), "The platform answered 501.")]
    [InlineData(HttpStatusCode.InternalServerError, typeof(PlatformUnavailableException), "The platform answered 500.")]
    [InlineData(HttpStatusCode.TooManyRequests, typeof(PlatformUnavailableException), "The platform answered 429.")]
    [InlineData(HttpStatusCode.RequestTimeout, typeof(PlatformUnavailableException), "The platform answered 408.")]
    [InlineData(HttpStatusCode.UnprocessableEntity, typeof(PlatformRequestRejectedException), "The platform refused the request with 422.")]
    [InlineData(HttpStatusCode.BadRequest, typeof(PlatformRequestRejectedException), "The platform refused the request with 400.")]
    [InlineData(HttpStatusCode.TemporaryRedirect, typeof(PlatformRequestRejectedException), "The platform refused the request with 307.")]
    [InlineData(HttpStatusCode.FailedDependency, typeof(WebSearchProviderFaultException), "The platform's search provider refused the platform's request (424).")]
    [InlineData(HttpStatusCode.Accepted, typeof(InvalidDataException), "The platform answered searchWeb with 202; the contract answers 200.")]
    public async Task Each_status_maps_to_its_failure_class(HttpStatusCode status, Type exception, string message)
    {
        var e = await Assert.ThrowsAnyAsync<Exception>(() => Client(PlatformStub.Replying(status, """{"type":"/api/codes/SEARCH_UNAVAILABLE"}""", "application/problem+json"))
            .SearchAsync(Query, 10, TestContext.Current.CancellationToken));

        Assert.Equal((exception, message), (e.GetType(), e.Message));
    }

    [Fact]
    public async Task A_200_that_is_not_JSON_and_an_unreachable_platform_are_the_platform_unavailable()
    {
        var ct = TestContext.Current.CancellationToken;
        var proxy = Client(PlatformStub.Replying(HttpStatusCode.OK, "<html>Proxy</html>", "text/html"));
        var down = Client(new PlatformStub(_ => throw new HttpRequestException(HttpRequestError.ConnectionError, "refused")));

        Assert.EndsWith("the answer is not JSON.", (await Assert.ThrowsAsync<PlatformUnavailableException>(() => proxy.SearchAsync(Query, 10, ct))).Message, StringComparison.Ordinal);
        Assert.Equal("The platform could not be reached (ConnectionError).",
            (await Assert.ThrowsAsync<PlatformUnavailableException>(() => down.SearchAsync(Query, 10, ct))).Message);
    }

    // The platform's answer as it writes it (SearchWebResponse.Of): each URL cut to 2,049 characters, so a longer one still
    // breaks the page-URL rules on the bank side; each title cut to 300 (never inside a surrogate pair); no snippet; ranks,
    // reasons and suggestions as given.
    [Fact]
    public void The_platform_cuts_each_url_and_title_and_sends_no_snippet()
    {
        var url = "https://news.example.test/" + new string('a', 3000);
        var title = new string('題', 299) + "𠀀";
        var answer = new WebSearchAnswer([new(1, url, new string('題', 400), "摘要"), new(2, null, title, null, PageProblems.TooManyRedirects)], "<div></div>");

        var sent = SearchWebResponse.Of(answer);

        Assert.Equal((1, "<div></div>"), (sent.SchemaVersion, sent.SearchSuggestions));
        Assert.Equal([new SearchWebResult(1, url[..2049], new string('題', 300)), new SearchWebResult(2, null, new string('題', 299), PageProblems.TooManyRedirects)], sent.Results);
        Assert.Equal("over 2048 characters", PageUrl.Read(sent.Results[0].Url).Broken);
    }
}

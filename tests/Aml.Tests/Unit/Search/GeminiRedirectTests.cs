using System.Diagnostics;
using System.Net;
using Aml.Core.Search;
using Aml.Infra.Search.Gemini;
using static Aml.Tests.Unit.Search.GeminiStandIn;

namespace Aml.Tests.Unit.Search;

[Unit(typeof(GeminiWebSearch))]
public class GeminiRedirectTests
{
    public static TheoryData<string, string, string?, string?, int> Redirects => new()
    {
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
        var last = name == "five" ? 5 : 6;
        return Moved(i == last ? $"https://news.example.test/{name}" : $"{Redirect}{name}-{i + 1}");
    }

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
        Assert.Equal(2, lookups);
    }

    private sealed class ApiOnly(HttpResponseMessage answer) : DelegatingHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            request.RequestUri!.Host == "gemini.example.test" ? Task.FromResult(answer) : base.SendAsync(request, cancellationToken);
    }

    [Theory]
    [MemberData(nameof(Redirects))]
    public async Task A_redirect_link_is_resolved_to_its_real_url_through_the_guard(string cell, string link, string? url, string? unresolved, int hops)
    {
        var fake = new Gemini(() => Json(Answer([(link, "T")])), Hop);
        var search = new GeminiWebSearch(new HttpClient(fake), Settings,
            WebStub.Dns(new Dictionary<string, string[]> { ["intranet.example.test"] = ["10.0.0.5"] }, new Dictionary<string, Exception> { ["nodns.example.test"] = new System.Net.Sockets.SocketException() }),
            TimeProvider.System);

        var result = Assert.Single((await search.SearchAsync(Query, 10, TestContext.Current.CancellationToken)).Results);

        Assert.Equal((url, unresolved), (result.Url, result.Unresolved));
        Assert.True(hops == fake.Requests.Count - 1, $"{cell}: {fake.Requests.Count - 1} hops");
        Assert.All(fake.Requests.Skip(1), r => Assert.StartsWith("https://vertexaisearch.cloud.google.com/", r.Url, StringComparison.Ordinal));
    }

    [Fact]
    public async Task A_link_cited_twice_is_resolved_once()
    {
        var fake = new Gemini(() => Json(Answer([(Redirect + "1", "A"), (Redirect + "1", "A")])), Hop);

        var results = (await SearchOver(fake).SearchAsync(Query, 10, TestContext.Current.CancellationToken)).Results;

        Assert.Equal(["1|https://news.example.test/a|A||", "2|https://news.example.test/a|A||"], results.Select(Row));
        Assert.Equal(2, fake.Requests.Count);
    }

    [Fact]
    public void The_handler_follows_no_redirect_and_propagates_no_trace_context()
    {
        using var handler = Assert.IsType<SocketsHttpHandler>(GeminiWebSearch.Handler(WebStub.Dns()));
        Assert.Equal((false, false, false), (handler.AllowAutoRedirect, handler.UseProxy, handler.UseCookies));
        Assert.NotNull(handler.ConnectCallback);
        Assert.IsType(DistributedContextPropagator.CreateNoOutputPropagator().GetType(), handler.ActivityHeadersPropagator);
    }

    [Fact]
    public void An_unresolved_link_is_link_unresolved_and_a_missing_url_is_url_refused()
    {
        var results = SearchFilter.Joined([], 1, SearchFilter.Judge([new WebSearchResult(1, null, "A", null, "TOO_MANY_REDIRECTS"), new WebSearchResult(2, null, "B", null)], ["news.example.test"]));

        Assert.Equal([(null, SearchResultOutcome.LinkUnresolved, "TOO_MANY_REDIRECTS"), (null, SearchResultOutcome.UrlRefused, "no URL")],
            results.Select(r => (r.Url, r.Outcome, r.Rule)));
    }
}

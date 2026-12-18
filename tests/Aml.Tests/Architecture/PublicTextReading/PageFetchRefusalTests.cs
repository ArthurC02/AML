using System.Net;
using System.Text;
using Aml.Core.PublicTextReading.Pages;
using Aml.Infra.PublicTextReading.Web;
using Aml.Infra.PublicTextReading.Web.Fetch;

namespace Aml.Tests.Architecture.PublicTextReading;

/// <summary>
/// A received URL (external-sources.md#received-url-source-2): the refusals that are caps (the size cap, the main-text
/// depth and the parse budget; the refusal table's other rows are in PageFetchTests), and a robots.txt that cannot be read
/// or redirects to a private address. Pages come from memory; hosts resolve from a table.
/// </summary>
[Architecture(typeof(PageUrl), typeof(PoliteFetcher))]
public class PageFetchRefusalTests
{
    private const string Allowed = "https://news.example.test";

    /// <summary>Each refusal reports its problem; a transient one (worth asking again later) says so.</summary>
    [Theory]
    [InlineData("/huge", "TOO_LARGE", false)]
    [InlineData("/deep", "NO_MAIN_TEXT", false)]
    [InlineData("/nested", "PARSE_OVER_BUDGET", false)]
    public async Task Every_refusal_is_reported_by_its_problem_code(string path, string? problem, bool transient)
    {
        var stub = new WebStub(u => u.AbsolutePath switch
        {
            "/robots.txt" => (HttpStatusCode.OK, "text/plain", "User-agent: *\nDisallow: /secret"u8.ToArray()),
            "/ok" => (HttpStatusCode.OK, "text/html", Encoding.UTF8.GetBytes("<html><body><article><p>被告王大明涉嫌詐欺，遭臺北地檢署提起公訴。</p></article></body></html>")),
            "/image" => (HttpStatusCode.OK, "image/png", [1, 2, 3]),
            "/huge" => (HttpStatusCode.OK, "text/html", new byte[PoliteFetcher.MaxBytes + 1]),
            "/gone" => (HttpStatusCode.Gone, "text/html", []),
            "/busy" => (HttpStatusCode.ServiceUnavailable, "text/html", []),
            "/slow-down" => (HttpStatusCode.TooManyRequests, "text/html", []),
            "/empty" => (HttpStatusCode.OK, "text/html", "<html><head><title>空白</title></head><body> </body></html>"u8.ToArray()),
            "/deep" => (HttpStatusCode.OK, "text/html", Encoding.UTF8.GetBytes(string.Concat(Enumerable.Repeat("<div>", 5_000)) + "內文")),
            // Parsed in time quadratic in its nesting, far past the parse budget, which stops it.
            "/nested" => (HttpStatusCode.OK, "text/html", Encoding.UTF8.GetBytes(string.Concat(Enumerable.Repeat("<div>", 200_000)) + "內文")),
            "/broken.pdf" => (HttpStatusCode.OK, "application/pdf", "%PDF-1.7 not really"u8.ToArray()),
            "/down" => throw new HttpRequestException("connection refused"),
            _ => (HttpStatusCode.NotFound, "text/html", []),
        });
        using var fetcher = new PoliteFetcher("test-agent", TimeSpan.Zero, WebStub.Dns(), stub);
        var page = await WebPages.ReadAsync(fetcher, new Uri(Allowed + path), TestContext.Current.CancellationToken);
        Assert.Equal((problem, transient), (page.Problem, page.Transient));
        Assert.Equal(problem is null, page.Text is not null);
        if (problem is null) Assert.Equal(("https://news.example.test/ok", "text/html", "被告王大明涉嫌詐欺，遭臺北地檢署提起公訴。"), (page.FinalUrl, page.MediaType, page.Text));
    }

    [Fact]
    public async Task A_robots_txt_that_cannot_be_read_is_transient_and_one_that_redirects_to_a_private_address_is_refused()
    {
        var stub = new WebStub(u => (u.Host, u.AbsolutePath) switch
        {
            ("down.example.test", "/robots.txt") => (HttpStatusCode.BadGateway, "text/plain", []),
            ("news.example.test", "/robots.txt") => (HttpStatusCode.MovedPermanently, "location:http://10.0.0.5/robots.txt", []),
            _ => (HttpStatusCode.OK, "text/html", "<p>x</p>"u8.ToArray()),
        });
        using var fetcher = new PoliteFetcher("test-agent", TimeSpan.Zero, WebStub.Dns(), stub);
        var ct = TestContext.Current.CancellationToken;
        Assert.Equal(new FetchResult(null, "ROBOTS_UNAVAILABLE", true), await fetcher.GetAsync(new Uri("https://down.example.test/a"), ct));
        Assert.Equal(new FetchResult(null, "URL_NOT_ALLOWED", false), await fetcher.GetAsync(new Uri("https://news.example.test/a"), ct));
        Assert.DoesNotContain(stub.RequestedUrls, u => u.Host == "10.0.0.5");
    }
}

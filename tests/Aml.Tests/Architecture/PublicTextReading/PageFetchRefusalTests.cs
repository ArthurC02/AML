using System.Net;
using System.Text;
using Aml.Core.PublicTextReading.Documents;
using Aml.Infra.PublicTextReading.Web;
using Aml.Infra.PublicTextReading.Web.Fetch;

namespace Aml.Tests.Architecture.PublicTextReading;

[Architecture(typeof(PageUrl), typeof(PoliteFetcher))]
public class PageFetchRefusalTests
{
    private const string Allowed = "https://news.example.test";

    [Theory]
    [InlineData("/huge", "TOO_LARGE")]
    [InlineData("/deep", "NO_MAIN_TEXT")]
    [InlineData("/nested", "PARSE_OVER_BUDGET")]
    public async Task Every_refusal_by_a_cap_is_reported_by_its_problem_code(string path, string problem)
    {
        var stub = new WebStub(u => u.AbsolutePath switch
        {
            "/huge" => (HttpStatusCode.OK, "text/html", new byte[PoliteFetcher.MaxBytes + 1]),
            "/deep" => (HttpStatusCode.OK, "text/html", Encoding.UTF8.GetBytes(string.Concat(Enumerable.Repeat("<div>", 5_000)) + "內文")),
            "/nested" => (HttpStatusCode.OK, "text/html", Encoding.UTF8.GetBytes(string.Concat(Enumerable.Repeat("<div>", 200_000)) + "內文")),
            _ => (HttpStatusCode.NotFound, "text/html", []),
        });
        using var fetcher = new PoliteFetcher("test-agent", TimeSpan.Zero, WebStub.Dns(), stub);
        var page = await new WebPages(fetcher).FetchAsync(new Uri(Allowed + path), TestContext.Current.CancellationToken);
        Assert.Equal((problem, false, (string?)null), (page.Problem, page.Retryable, page.Text));
    }

    [Fact]
    public async Task A_robots_txt_that_cannot_be_read_is_retryable_and_one_that_redirects_to_a_private_address_is_refused()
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

using System.Net;
using System.Net.Sockets;
using System.Text;
using Aml.Core.PublicTextReading.Documents;
using Aml.Infra.PublicTextReading.Web.Fetch;

namespace Aml.Tests.Unit.PublicTextReading;

[Unit(typeof(PoliteFetcher))]
public class FetchEdgeTests
{
    private const string Agent = "Mozilla/5.0 (compatible; AmlPoC-research/0.1)";
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static (HttpStatusCode, string, byte[]) Html(string body) => (HttpStatusCode.OK, "text/html", Encoding.UTF8.GetBytes(body));
    private static (HttpStatusCode, string, byte[]) NoRobots => (HttpStatusCode.NotFound, "text/plain", []);

    [Fact]
    public void A_relative_url_is_not_an_absolute_url() =>
        Assert.Equal("not an absolute URL", PageUrl.Broken(new Uri("/a/b", UriKind.Relative)));

    [Fact]
    public void A_robots_txt_starting_with_a_byte_order_mark_is_read() =>
        Assert.False(Robots.Parse((char)0xFEFF + "User-agent: *\nDisallow: /secret", Agent).Allows("/secret"));

    [Theory]
    [InlineData("socket")]
    [InlineData("argument")]
    public async Task A_host_whose_lookup_throws_is_unreachable_as_one_that_resolves_to_nothing(string kind)
    {
        Exception thrown = kind == "socket" ? new SocketException((int)SocketError.HostNotFound) : new ArgumentException("not a host name");
        var dns = WebStub.Dns(new Dictionary<string, string[]> { ["nowhere.example.test"] = [] }, new Dictionary<string, Exception> { ["broken.example.test"] = thrown });
        var stub = WebStub.ByPath(_ => Html("<p>x</p>"));
        using var fetcher = new PoliteFetcher("test-agent", TimeSpan.Zero, dns, stub);

        var broken = await fetcher.GetAsync(new Uri("https://broken.example.test/a"), Ct);
        var nowhere = await fetcher.GetAsync(new Uri("https://nowhere.example.test/a"), Ct);

        Assert.Equal(new FetchResult(null, "UNREACHABLE", true), broken);
        Assert.Equal(nowhere, broken);
        Assert.Empty(stub.Requested);
    }

    [Fact]
    public async Task A_redirect_to_a_host_whose_lookup_throws_is_unreachable()
    {
        var dns = WebStub.Dns(failing: new Dictionary<string, Exception> { ["broken.example.test"] = new SocketException((int)SocketError.HostNotFound) });
        var stub = WebStub.ByPath(p => p switch
        {
            "/robots.txt" => NoRobots,
            "/go" => (HttpStatusCode.Found, "location:https://broken.example.test/a", []),
            _ => Html("<p>x</p>"),
        });
        using var fetcher = new PoliteFetcher("test-agent", TimeSpan.Zero, dns, stub);

        Assert.Equal(new FetchResult(null, "UNREACHABLE", true), await fetcher.GetAsync(new Uri("https://news.example.test/go"), Ct));
    }
}

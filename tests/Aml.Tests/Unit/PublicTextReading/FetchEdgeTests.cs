using System.Net;
using System.Net.Sockets;
using System.Text;
using Aml.Core.PublicTextReading.Pages;
using Aml.Infra.PublicTextReading.Web.Fetch;

namespace Aml.Tests.Unit.PublicTextReading;

/// <summary>
/// The fetcher's reading of what is not a limit (external-sources.md#fetching): a relative URL, a robots.txt with a byte
/// order mark, and a resolver that throws. Pages come from memory; hosts resolve from a table.
/// </summary>
[Unit(typeof(PoliteFetcher))]
public class FetchEdgeTests
{
    private const string Agent = "Mozilla/5.0 (compatible; AmlPoC-research/0.1)";
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static (HttpStatusCode, string, byte[]) Html(string body) => (HttpStatusCode.OK, "text/html", Encoding.UTF8.GetBytes(body));
    private static (HttpStatusCode, string, byte[]) NoRobots => (HttpStatusCode.NotFound, "text/plain", []);

    // A relative URL (a redirect's Location before it is resolved) breaks the first rule instead of reaching the others.
    [Fact]
    public void A_relative_url_is_not_an_absolute_url() =>
        Assert.Equal("not an absolute URL", PageUrl.Broken(new Uri("/a/b", UriKind.Relative)));

    // RFC 9309 §2.2: the file is UTF-8, and a byte order mark before its first line is not part of that line.
    [Fact]
    public void A_robots_txt_starting_with_a_byte_order_mark_is_read() =>
        Assert.False(Robots.Parse((char)0xFEFF + "User-agent: *\nDisallow: /secret", Agent).Allows("/secret"));

    // ---- A resolver that throws is a name that does not resolve ----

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

    // A redirect hop to such a host alike.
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

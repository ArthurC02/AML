using System.Net;
using System.Text;
using Aml.Infra.PublicTextReading.Web.Fetch;

namespace Aml.Tests.Unit.PublicTextReading;

[Unit(typeof(Robots), typeof(PoliteFetcher))]
public class RobotsTests
{
    [Theory]
    [InlineData("/private/a", false)]
    [InlineData("/private/public/a", true)]
    [InlineData("/page.pdf", false)]
    [InlineData("/page.pdf?x=1", true)]
    [InlineData("/news/1", true)]
    public void Robots_rules_take_the_longest_match(string path, bool allowed)
    {
        var robots = Robots.Parse("""
            User-agent: Googlebot
            Disallow: /

            User-agent: *
            Disallow: /private
            Allow: /private/public
            Disallow: /*.pdf$
            Crawl-delay: 5
            """, "Mozilla/5.0 (compatible; AmlPoC-research/0.1)");
        Assert.Equal(allowed, robots.Allows(path));
        Assert.Equal(TimeSpan.FromSeconds(5), robots.CrawlDelay);
    }

    [Fact]
    public void A_crawler_named_in_robots_follows_its_own_group()
    {
        var robots = Robots.Parse("User-agent: amlpoc-research\nSitemap: /sitemap.xml\nUser-agent: other\nDisallow: /\n\nUser-agent: *\nAllow: /", "Mozilla/5.0 (compatible; AmlPoC-research/0.1)");
        Assert.False(robots.Allows("/news"));
        Assert.True(Robots.Parse("User-agent: Mozilla\nDisallow: /", "Mozilla/5.0 (compatible; AmlPoC-research/0.1)").Allows("/news"));
    }

    [Fact]
    public void A_rule_written_in_chinese_matches_the_encoded_path() =>
        Assert.False(Robots.Parse("User-agent: *\nDisallow: /政策/", "x").Allows(new Uri("https://x.tw/政策/a").PathAndQuery));

    [Fact]
    public void A_robots_txt_starting_with_a_byte_order_mark_is_read() =>
        Assert.False(Robots.Parse((char)0xFEFF + "User-agent: *\nDisallow: /secret", "x").Allows("/secret"));

    private static (HttpStatusCode, string, byte[]) Site(string path) => path switch
    {
        "/robots.txt" => (HttpStatusCode.OK, "text/plain", Encoding.UTF8.GetBytes("User-agent: *\nDisallow: /secret")),
        "/page" => (HttpStatusCode.OK, "text/html", Encoding.UTF8.GetBytes("<p>ok</p>")),
        "/huge" => (HttpStatusCode.OK, "application/pdf", new byte[PoliteFetcher.MaxBytes + 1]),
        "/go-secret" => (HttpStatusCode.Found, "location:/secret/2", []),
        "/go-page" => (HttpStatusCode.MovedPermanently, "location:/page", []),
        _ => (HttpStatusCode.NotFound, "text/html", []),
    };

    [Fact]
    public async Task The_fetcher_follows_robots_through_a_redirect_reads_them_once_a_host_and_stops_at_the_size_cap()
    {
        var handler = WebStub.ByPath(Site);
        using var fetcher = new PoliteFetcher("test-agent", TimeSpan.Zero, WebStub.Dns(), handler);
        var ct = TestContext.Current.CancellationToken;
        Assert.NotNull((await fetcher.GetAsync(new Uri("https://example.test/page"), ct)).Page);
        Assert.Equal("TOO_LARGE", (await fetcher.GetAsync(new Uri("https://example.test/huge"), ct)).Problem);
        Assert.Equal("ROBOTS_DISALLOWED", (await fetcher.GetAsync(new Uri("https://example.test/go-secret"), ct)).Problem);
        Assert.Equal("https://example.test/page", (await fetcher.GetAsync(new Uri("https://example.test/go-page"), ct)).Page!.Url.ToString());
        Assert.DoesNotContain(handler.Requested, p => p.StartsWith("/secret", StringComparison.Ordinal));
        Assert.Equal(1, handler.Requested.Count(p => p == "/robots.txt"));
    }

    [Fact]
    public async Task A_redirected_robots_txt_is_followed()
    {
        var handler = WebStub.ByPath(path => path switch
        {
            "/robots.txt" => (HttpStatusCode.Found, "location:/robots", []),
            "/robots" => (HttpStatusCode.OK, "text/plain", "User-agent: *\nDisallow: /secret"u8.ToArray()),
            _ => (HttpStatusCode.OK, "text/html", "<p>x</p>"u8.ToArray()),
        });
        using var fetcher = new PoliteFetcher("test-agent", TimeSpan.Zero, WebStub.Dns(), handler);
        Assert.NotNull((await fetcher.GetAsync(new Uri("https://example.test/page"), TestContext.Current.CancellationToken)).Page);
        Assert.Equal("ROBOTS_DISALLOWED", (await fetcher.GetAsync(new Uri("https://example.test/secret"), TestContext.Current.CancellationToken)).Problem);
    }
}

using System.Net;
using System.Net.Sockets;
using System.Text;
using Aml.Core.PublicTextReading.Pages;
using Aml.Infra.PublicTextReading.Web;

namespace Aml.Tests.Unit.Pages;

/// <summary>
/// The fetcher's limits on both sides of each boundary (external-sources.md#fetching): redirects, the body, the URL, the
/// robots.txt limits and its age, a robots.txt with a byte order mark, a resolver that throws, and the longest text a page
/// may hold. Pages come from memory; hosts resolve from a table; time moves only by <see cref="ManualTimeProvider.Advance"/>.
/// </summary>
public class FetchBoundaryTests
{
    private const string Agent = "Mozilla/5.0 (compatible; AmlPoC-research/0.1)";
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static (HttpStatusCode, string, byte[]) Html(string body) => (HttpStatusCode.OK, "text/html", Encoding.UTF8.GetBytes(body));
    private static (HttpStatusCode, string, byte[]) RobotsTxt(string body) => (HttpStatusCode.OK, "text/plain", Encoding.UTF8.GetBytes(body));
    private static (HttpStatusCode, string, byte[]) NoRobots => (HttpStatusCode.NotFound, "text/plain", []);

    // ---- Redirects: at most 5, for a page and for its robots.txt ----

    [Theory]
    [InlineData(5, null)]
    [InlineData(6, "TOO_MANY_REDIRECTS")]
    public async Task A_page_follows_five_redirects_and_not_six(int redirects, string? problem)
    {
        var stub = WebStub.ByPath(p => p switch
        {
            "/robots.txt" => NoRobots,
            _ when p.StartsWith("/hop/", StringComparison.Ordinal) && int.Parse(p[5..], System.Globalization.CultureInfo.InvariantCulture) is var n =>
                n < redirects ? (HttpStatusCode.Found, $"location:/hop/{n + 1}", []) : Html("<p>x</p>"),
            _ => (HttpStatusCode.NotFound, "text/html", []),
        });
        using var fetcher = new PoliteFetcher("test-agent", TimeSpan.Zero, WebStub.Dns(), stub);

        var got = await fetcher.GetAsync(new Uri("https://news.example.test/hop/0"), Ct);

        Assert.Equal((problem, problem is null, false), (got.Problem, got.Page is not null, got.Transient));
        Assert.Equal(Math.Min(redirects, PoliteFetcher.MaxRedirects) + 1, stub.Requested.Count(p => p.StartsWith("/hop/", StringComparison.Ordinal)));
    }

    // RFC 9309 §2.3.1.2: five redirects of a robots.txt are followed; one left over counts as no robots.txt (§2.3.1.3, unavailable: all allowed).
    [Theory]
    [InlineData(5, "ROBOTS_DISALLOWED")]
    [InlineData(6, null)]
    public async Task A_robots_txt_is_read_through_five_redirects_and_one_more_counts_as_none(int redirects, string? problem)
    {
        var stub = WebStub.ByPath(p => p switch
        {
            "/robots.txt" => (HttpStatusCode.MovedPermanently, "location:/robots/1", []),
            _ when p.StartsWith("/robots/", StringComparison.Ordinal) && int.Parse(p[8..], System.Globalization.CultureInfo.InvariantCulture) is var n =>
                n < redirects ? (HttpStatusCode.MovedPermanently, $"location:/robots/{n + 1}", []) : RobotsTxt("User-agent: *\nDisallow: /secret"),
            _ => Html("<p>x</p>"),
        });
        using var fetcher = new PoliteFetcher("test-agent", TimeSpan.Zero, WebStub.Dns(), stub);

        var got = await fetcher.GetAsync(new Uri("https://news.example.test/secret"), Ct);

        Assert.Equal((problem, problem is null), (got.Problem, got.Page is not null));
    }

    // ---- The body: at most PoliteFetcher.MaxBytes, also when no Content-Length says so ----
    // A Content-Length over the limit is refused before the body is read (PageFetchTests "/huge"); this body has none, so the
    // limit is the read's own (ReadAtMost).

    [Theory]
    [InlineData(0, true)]
    [InlineData(1, false)]
    public async Task A_chunked_body_is_taken_up_to_the_maximum_and_refused_one_byte_over(int over, bool taken)
    {
        using var fetcher = new PoliteFetcher("test-agent", TimeSpan.Zero, WebStub.Dns(), new Chunked(PoliteFetcher.MaxBytes + over));

        var got = await fetcher.GetAsync(new Uri("https://news.example.test/big"), Ct);

        Assert.Equal(taken ? (PoliteFetcher.MaxBytes, null) : (0, "TOO_LARGE"), (got.Page?.Body.Length ?? 0, got.Problem));
    }

    /// <summary>No robots.txt, and every page an HTML body of the given length sent without a Content-Length.</summary>
    private sealed class Chunked(int length) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            if (request.RequestUri!.AbsolutePath == "/robots.txt") return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound) { Content = new ByteArrayContent([]) });
            var content = new StreamContent(new Unseekable(new byte[length]));
            content.Headers.ContentType = new("text/html");
            Assert.Null(content.Headers.ContentLength);
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { RequestMessage = request, Content = content });
        }
    }

    /// <summary>A stream whose length cannot be known in advance, as a chunked reply's.</summary>
    private sealed class Unseekable(byte[] bytes) : MemoryStream(bytes)
    {
        public override bool CanSeek => false;
    }

    // ---- The URL: at most 2,048 characters as sent (escaped) ----

    [Fact]
    public void A_url_of_exactly_2048_characters_is_taken()
    {
        var url = "https://news.example.test/" + new string('a', PageUrl.MaxLength - "https://news.example.test/".Length);

        Assert.Equal((url, null), PageUrl.Read(url));
    }

    // A relative URL (a redirect's Location before it is resolved) breaks the first rule instead of reaching the others.
    [Fact]
    public void A_relative_url_is_not_an_absolute_url() =>
        Assert.Equal("not an absolute URL", PageUrl.Broken(new Uri("/a/b", UriKind.Relative)));

    // 300 CJK characters are 326 characters as written and 2,726 once escaped (9 a character).
    [Fact]
    public void A_url_short_as_written_but_over_the_limit_once_escaped_is_refused() =>
        Assert.Equal((null, "over 2048 characters"), PageUrl.Read("https://news.example.test/" + new string('文', 300)));

    // ---- robots.txt limits ----

    // Robots.MaxBytes of it is read: a rule whose last character lies past it is read without that character.
    [Theory]
    [InlineData(0, true)]
    [InlineData(1, false)]
    public async Task A_robots_txt_is_read_up_to_its_size_limit(int over, bool allowed)
    {
        const string head = "User-agent: *\n";
        const string rule = "Disallow: /p$";
        var robots = head + new string('#', Robots.MaxBytes - head.Length - rule.Length - 1 + over) + "\n" + rule;
        var stub = WebStub.ByPath(p => p == "/robots.txt" ? RobotsTxt(robots) : Html("<p>x</p>"));
        using var fetcher = new PoliteFetcher("test-agent", TimeSpan.Zero, WebStub.Dns(), stub);

        var got = await fetcher.GetAsync(new Uri("https://news.example.test/pq"), Ct);

        Assert.Equal(allowed ? null : "ROBOTS_DISALLOWED", got.Problem);
    }

    // At most 1,000 rules a group and 10,000 lines are read: the last rule within them holds, one past them is not read.
    [Theory]
    [InlineData(999, false)]
    [InlineData(1_000, true)]
    public void A_group_holds_at_most_1000_rules(int before, bool allowed)
    {
        var text = "User-agent: *\n" + string.Concat(Enumerable.Range(0, before).Select(i => $"Disallow: /r{i}\n")) + "Disallow: /last";

        Assert.Equal(allowed, Aml.Infra.PublicTextReading.Web.Robots.Parse(text, Agent).Allows("/last"));
    }

    [Theory]
    [InlineData(9_998, false)]
    [InlineData(9_999, true)]
    public void A_robots_txt_is_read_up_to_10000_lines(int before, bool allowed)
    {
        // Line 1 names the group; the rule is line before + 2.
        var text = "User-agent: *\n" + string.Concat(Enumerable.Repeat("#\n", before)) + "Disallow: /last";

        Assert.Equal(allowed, Aml.Infra.PublicTextReading.Web.Robots.Parse(text, Agent).Allows("/last"));
    }

    [Theory]
    [InlineData("60", 60)]
    [InlineData("61", 60)]
    [InlineData("-1", null)]
    [InlineData("soon", null)]
    public void A_crawl_delay_is_at_most_a_minute_and_one_not_a_number_of_seconds_is_ignored(string value, int? seconds) =>
        Assert.Equal(seconds is { } s ? TimeSpan.FromSeconds(s) : null, Aml.Infra.PublicTextReading.Web.Robots.Parse($"User-agent: *\nCrawl-delay: {value}", Agent).CrawlDelay);

    // RFC 9309 §2.2: the file is UTF-8, and a byte order mark before its first line is not part of that line.
    [Fact]
    public void A_robots_txt_starting_with_a_byte_order_mark_is_read() =>
        Assert.False(Aml.Infra.PublicTextReading.Web.Robots.Parse((char)0xFEFF + "User-agent: *\nDisallow: /secret", Agent).Allows("/secret"));

    // RFC 9309 §2.4: a robots.txt is not used for more than 24 hours; past that it is read again and its new rules obeyed.
    [Theory]
    [InlineData(23 * 60 + 59, 1, null)]
    [InlineData(24 * 60 + 1, 2, "ROBOTS_DISALLOWED")]
    public async Task A_robots_txt_is_read_again_after_24_hours(int minutes, int robotsRequests, string? problem)
    {
        var clock = new ManualTimeProvider(new DateTimeOffset(2026, 12, 8, 0, 0, 0, TimeSpan.Zero));
        var rules = "User-agent: *\nDisallow: /old";
        var stub = WebStub.ByPath(p => p == "/robots.txt" ? RobotsTxt(rules) : Html("<p>x</p>"));
        using var fetcher = new PoliteFetcher("test-agent", TimeSpan.Zero, WebStub.Dns(), stub, clock);
        Assert.NotNull((await fetcher.GetAsync(new Uri("https://news.example.test/secret"), Ct)).Page);

        rules = "User-agent: *\nDisallow: /secret";
        clock.Advance(TimeSpan.FromMinutes(minutes));
        var got = await fetcher.GetAsync(new Uri("https://news.example.test/secret"), Ct);

        Assert.Equal((robotsRequests, problem), (stub.Requested.Count(p => p == "/robots.txt"), got.Problem));
    }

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

    // ---- The longest text a page may hold: the text readText reads (ReadTextItem.MaxTextLength) ----

    [Theory]
    [InlineData(0, null)]
    [InlineData(1, "TEXT_TOO_LONG")]
    public async Task A_page_text_over_the_contract_s_limit_is_refused_and_one_at_it_is_read(int over, string? problem)
    {
        var text = new string('a', ReadTextItem.MaxTextLength + over);
        var stub = WebStub.ByPath(p => p == "/robots.txt" ? NoRobots : Html($"<html><body><article><p>{text}</p></article></body></html>"));
        using var fetcher = new PoliteFetcher("test-agent", TimeSpan.Zero, WebStub.Dns(), stub);

        var page = await WebPages.ReadAsync(fetcher, new Uri("https://news.example.test/long"), Ct);

        Assert.Equal((problem, false, problem is null ? ReadTextItem.MaxTextLength : -1), (page.Problem, page.Transient, page.Text?.Length ?? -1));
        Assert.NotNull(page.ContentHash); // refused with what was fetched, as a page with no main text is
    }
}

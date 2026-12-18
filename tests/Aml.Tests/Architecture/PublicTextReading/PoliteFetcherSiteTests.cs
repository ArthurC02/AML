using System.Collections.Concurrent;
using System.Net;
using Aml.Infra.PublicTextReading.Web.Fetch;

namespace Aml.Tests.Architecture.PublicTextReading;

/// <summary>
/// Politeness is per site (external-sources.md#fetching, #common-path): one request at a time to a site, the
/// delay between its requests, its robots.txt fetched once; different sites do not wait on each other. Replies are held
/// and released by the test; time moves only by <see cref="ManualTimeProvider.Advance"/>.
/// </summary>
[Architecture(typeof(PoliteFetcher))]
public class PoliteFetcherSiteTests
{
    private static readonly DateTimeOffset T0 = new(2026, 11, 28, 0, 0, 0, TimeSpan.Zero);
    private static readonly TimeSpan Hang = TimeSpan.FromSeconds(10); // only so that a broken lock fails instead of hanging

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    // robots.txt missing (allows everything) unless the test answers it; a path starting "/held" waits for Release.
    private static (HttpStatusCode, string, string)? Default(Uri u) => u.AbsolutePath switch
    {
        "/robots.txt" => (HttpStatusCode.NotFound, "text/plain", ""),
        var p when p.StartsWith("/held", StringComparison.Ordinal) => null,
        _ => (HttpStatusCode.OK, "text/html", "<p>x</p>"),
    };

    [Fact]
    public async Task A_site_whose_reply_is_pending_does_not_hold_up_another_site()
    {
        var web = new Web(Default);
        using var fetcher = new PoliteFetcher("test-agent", TimeSpan.Zero, WebStub.Dns(), web);
        var a = fetcher.GetAsync(new Uri("https://a.example.test/held"), Ct);
        await web.Arrived("https://a.example.test/held").WaitAsync(Hang, Ct);

        var b = await fetcher.GetAsync(new Uri("https://b.example.test/page"), Ct).WaitAsync(Hang, Ct);

        Assert.Equal("https://b.example.test/page", b.Page?.Url.AbsoluteUri);
        Assert.False(a.IsCompleted);
        web.Release("https://a.example.test/held");
        Assert.Equal("https://a.example.test/held", (await a.WaitAsync(Hang, Ct)).Page?.Url.AbsoluteUri);
    }

    [Fact]
    public async Task One_site_gets_one_request_at_a_time_and_the_delay_between_them()
    {
        var clock = new Clock(new ManualTimeProvider(T0));
        var web = new Web(Default);
        using var fetcher = new PoliteFetcher("test-agent", TimeSpan.FromSeconds(1), WebStub.Dns(), web, clock);
        var first = fetcher.GetAsync(new Uri("https://a.example.test/held/1"), Ct);
        await clock.Timers.WaitAsync(Hang, Ct);                 // the page waits out the delay after its robots.txt
        var second = fetcher.GetAsync(new Uri("https://a.example.test/held/2"), Ct);
        clock.Advance(TimeSpan.FromSeconds(1));
        await web.Arrived("https://a.example.test/held/1").WaitAsync(Hang, Ct);
        Assert.False(web.HasArrived("https://a.example.test/held/2"));

        web.Release("https://a.example.test/held/1");
        Assert.NotNull((await first.WaitAsync(Hang, Ct)).Page);
        await clock.Timers.WaitAsync(Hang, Ct);                 // the second request waits its delay from the first
        clock.Advance(TimeSpan.FromMilliseconds(999));
        Assert.False(web.HasArrived("https://a.example.test/held/2"));
        clock.Advance(TimeSpan.FromMilliseconds(1));
        await web.Arrived("https://a.example.test/held/2").WaitAsync(Hang, Ct);
        web.Release("https://a.example.test/held/2");

        Assert.NotNull((await second.WaitAsync(Hang, Ct)).Page);
        Assert.Equal(["https://a.example.test/robots.txt", "https://a.example.test/held/1", "https://a.example.test/held/2"], web.Requested);
    }

    [Fact]
    public async Task A_long_crawl_delay_on_one_site_does_not_delay_another()
    {
        var clock = new Clock(new ManualTimeProvider(T0));
        var web = new Web(u => (u.Host, u.AbsolutePath) switch
        {
            ("a.example.test", "/robots.txt") => (HttpStatusCode.OK, "text/plain", "User-agent: *\nCrawl-delay: 60"),
            _ => Default(u),
        });
        using var fetcher = new PoliteFetcher("test-agent", TimeSpan.Zero, WebStub.Dns(), web, clock);
        var a = fetcher.GetAsync(new Uri("https://a.example.test/page"), Ct);
        await clock.Timers.WaitAsync(Hang, Ct);                 // a's page waits out its 60 s Crawl-delay

        var b = await fetcher.GetAsync(new Uri("https://b.example.test/page"), Ct).WaitAsync(Hang, Ct);

        Assert.NotNull(b.Page);
        Assert.False(a.IsCompleted);
        clock.Advance(TimeSpan.FromSeconds(60));
        Assert.NotNull((await a.WaitAsync(Hang, Ct)).Page);
    }

    [Fact]
    public async Task A_redirect_to_another_site_waits_for_that_sites_delay()
    {
        var clock = new Clock(new ManualTimeProvider(T0));
        var web = new Web(u => (u.Host, u.AbsolutePath) switch
        {
            ("b.example.test", "/robots.txt") => (HttpStatusCode.OK, "text/plain", "User-agent: *\nCrawl-delay: 5"),
            ("a.example.test", "/go") => (HttpStatusCode.Found, "location:https://b.example.test/land", ""),
            _ => Default(u),
        });
        using var fetcher = new PoliteFetcher("test-agent", TimeSpan.Zero, WebStub.Dns(), web, clock);
        var got = fetcher.GetAsync(new Uri("https://a.example.test/go"), Ct);
        await clock.Timers.WaitAsync(Hang, Ct);                 // the hop to b waits b's Crawl-delay from b's robots.txt
        clock.Advance(TimeSpan.FromSeconds(5) - TimeSpan.FromTicks(1));
        Assert.False(web.HasArrived("https://b.example.test/land"));
        clock.Advance(TimeSpan.FromTicks(1));

        Assert.Equal("https://b.example.test/land", (await got.WaitAsync(Hang, Ct)).Page?.Url.AbsoluteUri);
        Assert.Equal(["https://a.example.test/robots.txt", "https://a.example.test/go", "https://b.example.test/robots.txt", "https://b.example.test/land"], web.Requested);
    }

    [Fact]
    public async Task Two_fetches_redirecting_across_each_other_both_complete()
    {
        var web = new Web(u => (u.Host, u.AbsolutePath) switch
        {
            (_, "/held/go") => null,
            _ => Default(u),
        });
        using var fetcher = new PoliteFetcher("test-agent", TimeSpan.Zero, WebStub.Dns(), web);
        var ab = fetcher.GetAsync(new Uri("https://a.example.test/held/go"), Ct);
        var ba = fetcher.GetAsync(new Uri("https://b.example.test/held/go"), Ct);
        await Task.WhenAll(web.Arrived("https://a.example.test/held/go"), web.Arrived("https://b.example.test/held/go")).WaitAsync(Hang, Ct);

        web.Release("https://a.example.test/held/go", HttpStatusCode.Found, "location:https://b.example.test/land");
        web.Release("https://b.example.test/held/go", HttpStatusCode.Found, "location:https://a.example.test/land");

        var got = await Task.WhenAll(ab, ba).WaitAsync(Hang, Ct);
        Assert.Equal(["https://b.example.test/land", "https://a.example.test/land"], got.Select(r => r.Page?.Url.AbsoluteUri));
    }

    [Fact]
    public async Task Cancelling_a_fetch_waiting_for_its_site_ends_the_wait_and_frees_nothing_it_did_not_hold()
    {
        var web = new Web(Default);
        using var fetcher = new PoliteFetcher("test-agent", TimeSpan.Zero, WebStub.Dns(), web);
        var first = fetcher.GetAsync(new Uri("https://a.example.test/held"), Ct);
        await web.Arrived("https://a.example.test/held").WaitAsync(Hang, Ct);
        using var cancel = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        var waiting = fetcher.GetAsync(new Uri("https://a.example.test/other"), cancel.Token);

        await cancel.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => waiting.WaitAsync(Hang, Ct));
        Assert.False(first.IsCompleted);
        web.Release("https://a.example.test/held");
        Assert.NotNull((await first.WaitAsync(Hang, Ct)).Page);
        Assert.NotNull((await fetcher.GetAsync(new Uri("https://a.example.test/after"), Ct).WaitAsync(Hang, Ct)).Page);
        Assert.DoesNotContain("https://a.example.test/other", web.Requested);
    }

    [Fact]
    public async Task Cancelling_a_fetch_waiting_out_its_sites_delay_ends_the_wait()
    {
        var clock = new Clock(new ManualTimeProvider(T0));
        var web = new Web(Default);
        using var fetcher = new PoliteFetcher("test-agent", TimeSpan.FromSeconds(1), WebStub.Dns(), web, clock);
        using var cancel = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        var waiting = fetcher.GetAsync(new Uri("https://a.example.test/page"), cancel.Token);
        await clock.Timers.WaitAsync(Hang, Ct);

        await cancel.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => waiting.WaitAsync(Hang, Ct));
        clock.Advance(TimeSpan.FromSeconds(1));
        Assert.NotNull((await fetcher.GetAsync(new Uri("https://a.example.test/after"), Ct).WaitAsync(Hang, Ct)).Page);
        Assert.Equal(["https://a.example.test/robots.txt", "https://a.example.test/after"], web.Requested);
    }

    // The request's time limit covers its body: a body that drips (a page's, or a robots.txt's while the site's robots
    // gate is held) ends at the limit as a connection that timed out, not at the job's deadline.
    [Theory]
    [InlineData("/page", "UNREACHABLE")]
    [InlineData("/robots.txt", "ROBOTS_UNAVAILABLE")]
    public async Task A_body_that_drips_past_the_request_limit_ends_as_timed_out(string drippingPath, string problem)
    {
        var clock = new Clock(new ManualTimeProvider(T0));
        var body = new DrippingBody();
        using var fetcher = new PoliteFetcher("test-agent", TimeSpan.Zero, WebStub.Dns(), new DripWeb(drippingPath, body), clock);
        var got = fetcher.GetAsync(new Uri("https://a.example.test/page"), Ct);
        await body.Reading.Task.WaitAsync(Hang, Ct);

        clock.Advance(PoliteFetcher.RequestTimeout - TimeSpan.FromTicks(1));
        Assert.False(got.IsCompleted);
        clock.Advance(TimeSpan.FromTicks(1));

        var result = await got.WaitAsync(Hang, Ct);
        Assert.Equal(((Fetched?)null, (string?)problem, true), (result.Page, result.Problem, result.Transient));
    }

    [Fact]
    public async Task Concurrent_first_requests_to_a_site_fetch_its_robots_txt_once()
    {
        var web = new Web(u => u.AbsolutePath == "/robots.txt" ? null : Default(u));
        using var fetcher = new PoliteFetcher("test-agent", TimeSpan.Zero, WebStub.Dns(), web);
        var first = fetcher.GetAsync(new Uri("https://a.example.test/1"), Ct);
        await web.Arrived("https://a.example.test/robots.txt").WaitAsync(Hang, Ct);
        var second = fetcher.GetAsync(new Uri("https://a.example.test/2"), Ct);

        web.Release("https://a.example.test/robots.txt", HttpStatusCode.NotFound, "text/plain", "");

        Assert.All(await Task.WhenAll(first, second).WaitAsync(Hang, Ct), r => Assert.NotNull(r.Page));
        Assert.Single(web.Requested, "https://a.example.test/robots.txt");
    }

    /// <summary>
    /// At the cap the sites no fetch uses and whose delay has passed are dropped (their robots.txt is fetched again);
    /// a site still inside its Crawl-delay is kept with its rules. Below the cap an idle site past its delay is kept.
    /// </summary>
    [Fact]
    public async Task At_the_cap_idle_sites_are_dropped_and_a_site_inside_its_delay_is_kept()
    {
        var clock = new Clock(new ManualTimeProvider(T0));
        var web = new Web(u => (u.Host, u.AbsolutePath) switch
        {
            ("keep.example.test", "/robots.txt") => (HttpStatusCode.OK, "text/plain", "User-agent: *\nCrawl-delay: 60\nDisallow: /secret"),
            _ => Default(u),
        });
        using var fetcher = new PoliteFetcher("test-agent", TimeSpan.Zero, WebStub.Dns(), web, clock);
        Assert.Equal("ROBOTS_DISALLOWED", (await fetcher.GetAsync(new Uri("https://keep.example.test/secret"), Ct)).Problem);
        for (var i = 0; i < PoliteFetcher.MaxHosts - 2; i++)
            Assert.NotNull((await fetcher.GetAsync(new Uri($"https://h{i}.example.test/p"), Ct)).Page);

        Assert.NotNull((await fetcher.GetAsync(new Uri("https://h0.example.test/p"), Ct)).Page);
        Assert.Single(web.Requested, "https://h0.example.test/robots.txt");
        Assert.NotNull((await fetcher.GetAsync(new Uri($"https://h{PoliteFetcher.MaxHosts - 2}.example.test/p"), Ct)).Page);

        Assert.NotNull((await fetcher.GetAsync(new Uri("https://new.example.test/p"), Ct)).Page);

        Assert.Equal("ROBOTS_DISALLOWED", (await fetcher.GetAsync(new Uri("https://keep.example.test/secret"), Ct)).Problem);
        for (var i = 0; i < PoliteFetcher.MaxHosts - 1; i++)
            Assert.NotNull((await fetcher.GetAsync(new Uri($"https://h{i}.example.test/p"), Ct)).Page);
        int Robots(string host) => web.Requested.Count(u => u == $"https://{host}.example.test/robots.txt");
        Assert.All(Enumerable.Range(0, PoliteFetcher.MaxHosts - 1), i => Assert.Equal(2, Robots($"h{i}")));
        Assert.Equal((1, 1), (Robots("keep"), Robots("new")));
        Assert.Equal(2 * (PoliteFetcher.MaxHosts - 1) + 2, web.Requested.Count(u => u.EndsWith("/robots.txt", StringComparison.Ordinal)));
    }

    /// <summary>The web from memory: a reply given by the function, or, where it gives none, held until the test releases it.</summary>
    private sealed class Web(Func<Uri, (HttpStatusCode Status, string Type, string Body)?> reply) : HttpMessageHandler
    {
        private readonly ConcurrentDictionary<string, TaskCompletionSource> _arrived = new();
        private readonly ConcurrentDictionary<string, TaskCompletionSource<(HttpStatusCode, string, string)>> _held = new();
        private readonly ConcurrentQueue<string> _requested = new();

        public IReadOnlyList<string> Requested => [.. _requested];

        public Task Arrived(string url) => Signal(url).Task;

        public bool HasArrived(string url) => Signal(url).Task.IsCompleted;

        public void Release(string url, HttpStatusCode status = HttpStatusCode.OK, string type = "text/html", string body = "<p>x</p>") =>
            Held(url).SetResult((status, type, body));

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var url = request.RequestUri!.AbsoluteUri;
            _requested.Enqueue(url);
            Signal(url).TrySetResult();
            var (status, type, body) = reply(request.RequestUri) ?? await Held(url).Task.WaitAsync(cancellationToken);
            var response = new HttpResponseMessage(status) { RequestMessage = request, Content = new StringContent(body) };
            if (type.StartsWith("location:", StringComparison.Ordinal)) response.Headers.Location = new Uri(type["location:".Length..]);
            else response.Content.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue(type);
            return response;
        }

        private TaskCompletionSource Signal(string url) => _arrived.GetOrAdd(url, _ => new(TaskCreationOptions.RunContinuationsAsynchronously));

        private TaskCompletionSource<(HttpStatusCode, string, string)> Held(string url) =>
            _held.GetOrAdd(url, _ => new(TaskCreationOptions.RunContinuationsAsynchronously));
    }

    /// <summary>The manual clock, counting the delay timers made on it (not a request's time limit), so a test knows a
    /// delay is being waited out.</summary>
    private sealed class Clock(ManualTimeProvider inner) : TimeProvider
    {
        public SemaphoreSlim Timers { get; } = new(0);

        public override DateTimeOffset GetUtcNow() => inner.GetUtcNow();
        public override long GetTimestamp() => inner.GetTimestamp();
        public override long TimestampFrequency => inner.TimestampFrequency;
        public void Advance(TimeSpan by) => inner.Advance(by);

        public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
        {
            var timer = inner.CreateTimer(callback, state, dueTime, period);
            if (dueTime != PoliteFetcher.RequestTimeout) Timers.Release();
            return timer;
        }
    }

    /// <summary>A body that sends nothing and never ends: it waits until its read is cancelled.</summary>
    private sealed class DrippingBody : Stream
    {
        public TaskCompletionSource Reading { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            Reading.TrySetResult();
            await Task.Delay(Timeout.Infinite, cancellationToken);
            return 0;
        }

        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
        public override void Flush() { }
        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }

    /// <summary>robots.txt missing and every page a short HTML reply, except the path given, whose body drips.</summary>
    private sealed class DripWeb(string drippingPath, DrippingBody body) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var path = request.RequestUri!.AbsolutePath;
            var robots = path == "/robots.txt";
            HttpContent content = path == drippingPath ? new StreamContent(body) : new StringContent(robots ? "" : "<p>x</p>");
            content.Headers.ContentType = new(robots ? "text/plain" : "text/html");
            var status = robots && path != drippingPath ? HttpStatusCode.NotFound : HttpStatusCode.OK;
            return Task.FromResult(new HttpResponseMessage(status) { RequestMessage = request, Content = content });
        }
    }
}

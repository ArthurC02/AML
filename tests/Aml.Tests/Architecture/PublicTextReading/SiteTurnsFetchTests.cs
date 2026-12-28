using System.Collections.Concurrent;
using System.Net;
using System.Text;
using Aml.Hosting.PublicTextReading;
using Aml.Infra.GoogleCloud;
using Aml.Infra.PublicTextReading.GoogleCloud.Fetch;
using Aml.Infra.PublicTextReading.Web.Fetch;
using Microsoft.Extensions.DependencyInjection;

namespace Aml.Tests.Architecture.PublicTextReading;

[Architecture(typeof(BucketSiteTurns), typeof(PoliteFetcher))]
public sealed class SiteTurnsFetchTests : SiteTurnsTestBase
{
    private sealed class Answers(HttpStatusCode? status) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            status is { } s ? Task.FromResult(new HttpResponseMessage(s)) : throw new HttpRequestException("no answer");
    }

    [Theory]
    [InlineData(null)]
    [InlineData(HttpStatusCode.TooManyRequests)]
    [InlineData(HttpStatusCode.ServiceUnavailable)]
    public async Task With_the_bucket_unavailable_nothing_is_fetched_and_the_job_retries(HttpStatusCode? status)
    {
        using var bucket = new Answers(status);
        using var http = new HttpClient(bucket);
        var web = new Web(_clock, "");
        using var fetcher = Fetcher(web, new BucketSiteTurns(new GoogleApi(http, _cloud, _clock), Settings, _clock));

        var got = fetcher.GetAsync(new Uri($"https://{Site}/a"), Ct);
        await RunAsync(Second, got);

        Assert.Equal(new FetchResult(null, "ROBOTS_UNAVAILABLE", true), await got);
        Assert.Empty(web.Sent);
    }

    [Fact]
    public async Task A_right_not_given_is_a_fault_and_not_a_site_that_cannot_be_reached()
    {
        using var bucket = new Answers(HttpStatusCode.Forbidden);
        using var http = new HttpClient(bucket);
        var turns = new BucketSiteTurns(new GoogleApi(http, _cloud, _clock), Settings, _clock);

        Assert.Equal(HttpStatusCode.Forbidden, (await Assert.ThrowsAsync<GoogleApiException>(() => turns.TakeAsync(Site, Second, gapKnown: true, Ct))).Status);
    }

    private PoliteFetcher Fetcher(Web web, ISiteTurns turns) => new("test-agent", Second, WebStub.Dns(), web, new DelaysOnly(_clock), turns);

    [Fact]
    public async Task Two_fetchers_over_one_bucket_send_a_site_one_request_a_gap()
    {
        var web = new Web(_clock, "");
        using var a = Fetcher(web, Instance());
        using var b = Fetcher(web, Instance());

        await RunAsync(TimeSpan.FromMilliseconds(500), a.GetAsync(new Uri($"https://{Site}/a"), Ct), b.GetAsync(new Uri($"https://{Site}/b"), Ct));

        Assert.Equal([("/robots.txt", 0), ("/robots.txt", 1.5), ("/a", 3), ("/b", 4.5)], web.Sent);
    }

    [Fact]
    public async Task A_crawl_delay_one_fetcher_knows_holds_for_another_s_robots_request_too()
    {
        var web = new Web(_clock, "User-agent: *\nCrawl-delay: 5");
        using var a = Fetcher(web, Instance());
        using var b = Fetcher(web, Instance());

        foreach (var (fetcher, path) in new[] { (a, "/1"), (b, "/2"), (a, "/3") })
            await RunAsync(TimeSpan.FromMilliseconds(500), fetcher.GetAsync(new Uri($"https://{Site}{path}"), Ct));

        Assert.Equal([("/robots.txt", 0), ("/1", 5.5), ("/robots.txt", 11), ("/2", 16.5), ("/3", 22)], web.Sent);
    }

    [Theory]
    [InlineData(0, "ROBOTS_UNAVAILABLE", 0)]
    [InlineData(1, "UNREACHABLE", 1)]
    public async Task Without_its_turn_a_request_is_not_sent_and_the_fetch_is_retryable(int granted, string problem, int sent)
    {
        var web = new Web(_clock, "User-agent: *\nCrawl-delay: 5");
        var turns = new Granted(granted);
        using var fetcher = Fetcher(web, turns);

        var got = fetcher.GetAsync(new Uri($"https://{Site}/a"), Ct);
        await RunAsync(Second, got);

        Assert.Equal(new FetchResult(null, problem, true), await got);
        Assert.Equal(sent, web.Sent.Count);
        Assert.Equal(new[] { (Site, 1.0, false), (Site, 5.0, true) }.Take(granted + 1), turns.Asked);
    }

    [Fact]
    public async Task The_composed_fetcher_takes_the_registered_turns()
    {
        var turns = new Granted(0);
        var services = new ServiceCollection();
        services.AddDocumentReading();
        services.AddSingleton<ISiteTurns>(turns);
        await using var host = services.BuildServiceProvider();

        Assert.Equal("ROBOTS_UNAVAILABLE", (await host.GetRequiredService<PoliteFetcher>().GetAsync(new Uri("https://203.0.113.7/a"), Ct)).Problem);
        Assert.Equal([("203.0.113.7", 1.0, false)], turns.Asked);
    }

    private sealed class Granted(int turns) : ISiteTurns
    {
        public List<(string Authority, double Gap, bool GapKnown)> Asked { get; } = [];

        public Task<bool> TakeAsync(string authority, TimeSpan gap, bool gapKnown, CancellationToken ct)
        {
            Asked.Add((authority, gap.TotalSeconds, gapKnown));
            return Task.FromResult(Asked.Count <= turns);
        }
    }

    private sealed class Web(ManualTimeProvider clock, string robots) : HttpMessageHandler
    {
        public ConcurrentQueue<(string Path, double At)> Sent { get; } = new();

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var path = request.RequestUri!.AbsolutePath;
            Sent.Enqueue((path, (clock.GetUtcNow() - T0).TotalSeconds));
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { RequestMessage = request, Content = new StringContent(path == "/robots.txt" ? robots : "<p>x</p>", Encoding.UTF8, "text/html") });
        }
    }

    private sealed class DelaysOnly(ManualTimeProvider inner) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => inner.GetUtcNow();

        public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period) =>
            inner.CreateTimer(callback, state, dueTime == PoliteFetcher.RequestTimeout ? Timeout.InfiniteTimeSpan : dueTime, period);
    }
}

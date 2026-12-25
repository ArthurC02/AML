using System.Collections.Concurrent;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using Aml.Hosting.PublicTextReading;
using Aml.Infra.GoogleCloud;
using Aml.Infra.PublicTextReading.GoogleCloud.Fetch;
using Aml.Infra.PublicTextReading.GoogleCloud.Pages;
using Aml.Infra.PublicTextReading.Web.Fetch;
using Microsoft.Extensions.DependencyInjection;

namespace Aml.Tests.Architecture.PublicTextReading;

/// <summary>
/// A site's delay among instances (external-sources.md#among-instances): each "instance" is a turn-taker or a fetcher of its
/// own, sharing only the bucket from memory. Time moves only by <see cref="ManualTimeProvider.Advance"/>.
/// </summary>
[Architecture(typeof(BucketSiteTurns), typeof(PoliteFetcher))]
public sealed class BucketSiteTurnsTests : IDisposable
{
    private const string Site = "news.example.test";
    private static readonly DateTimeOffset T0 = new(2026, 12, 24, 0, 0, 0, TimeSpan.Zero);
    private static readonly TimeSpan Second = TimeSpan.FromSeconds(1);
    private static readonly TimeSpan Hang = TimeSpan.FromSeconds(10); // only so that a broken turn fails instead of hanging

    private readonly ManualTimeProvider _clock = new(T0);
    private readonly CloudStandIn _cloud;

    public BucketSiteTurnsTests() => _cloud = new CloudStandIn(_clock);

    public void Dispose() => _cloud.Dispose();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static readonly CloudPageSettings Settings = new("bucket-1");

    private BucketSiteTurns Instance() => new(_cloud.Api(), Settings, _clock);

    // The work is stopped when each part of it has ended or waits on the clock; only then does the clock move.
    private async Task RunAsync(TimeSpan step, params Task[] work)
    {
        while (work.Any(w => !w.IsCompleted))
        {
            Assert.True(SpinWait.SpinUntil(() => work.Count(w => w.IsCompleted) + _clock.TimersPending >= work.Length, Hang));
            _clock.Advance(step);
        }
        await Task.WhenAll(work);
    }

    // ---- The turns ----

    // Two instances taking two turns each. A step lets one instance's next bucket request through, or moves the clock 0.3 s
    // (twice is past a turn's slack), so a turn is read, written and used in every order of the first six steps.
    [Fact]
    public async Task In_every_interleaving_two_instances_requests_are_a_gap_apart()
    {
        const int Steps = 6;
        for (var schedule = 0; schedule < Math.Pow(3, Steps); schedule++)
        {
            int[] steps = [.. Enumerable.Range(0, Steps).Select(i => schedule / (int)Math.Pow(3, i) % 3)];
            // On a thread with no synchronization context each step runs through to the next wait before it returns.
            var sent = await Task.Run(() => InterleavedAsync(steps), Ct);

            Assert.Equal(4, sent.Count);
            Assert.All(sent.Order().Zip(sent.Order().Skip(1)), pair => Assert.True(pair.Second - pair.First >= Second, $"schedule {schedule}: {string.Join(", ", sent.Order())}"));
        }
    }

    private static async Task<IReadOnlyCollection<DateTimeOffset>> InterleavedAsync(int[] schedule)
    {
        var clock = new ManualTimeProvider(T0);
        using var cloud = new CloudStandIn(clock);
        using var first = new Stepped(cloud);
        using var second = new Stepped(cloud);
        Stepped[] instances = [first, second];
        var sent = new ConcurrentQueue<DateTimeOffset>();
        async Task TwiceAsync(Stepped instance)
        {
            var turns = new BucketSiteTurns(new GoogleApi(new HttpClient(instance, disposeHandler: false), cloud, clock), Settings, clock);
            for (var turn = 0; turn < 2; turn++)
            {
                Assert.True(await turns.TakeAsync(Site, Second, gapKnown: true, Ct));
                sent.Enqueue(clock.GetUtcNow());
            }
        }
        Task[] work = [.. instances.Select(TwiceAsync)];
        void Quiet() => Assert.True(SpinWait.SpinUntil(() => work.Count(w => w.IsCompleted) + instances.Count(i => i.Waiting) + clock.TimersPending >= 2, Hang));
        foreach (var step in schedule)
        {
            Quiet();
            if (step == 2) clock.Advance(TimeSpan.FromMilliseconds(300));
            else instances[step].Let();
        }
        while (work.Any(w => !w.IsCompleted))
        {
            Quiet();
            if (instances.Any(i => i.Waiting)) instances.First(i => i.Waiting).Let();
            else clock.Advance(TimeSpan.FromMilliseconds(100));
        }
        await Task.WhenAll(work);
        return sent;
    }

    /// <summary>One instance's way to the bucket, each request held until the test lets it through.</summary>
    private sealed class Stepped(CloudStandIn cloud) : HttpMessageHandler
    {
        private readonly HttpMessageInvoker _cloud = new(cloud, disposeHandler: false);
        private TaskCompletionSource? _held;

        public bool Waiting => Volatile.Read(ref _held) is not null;

        public void Let() => Interlocked.Exchange(ref _held, null)?.SetResult();

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var held = new TaskCompletionSource(); // its continuation runs in Let
            Volatile.Write(ref _held, held);
            await held.Task;
            return await _cloud.SendAsync(request, cancellationToken);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) _cloud.Dispose();
            base.Dispose(disposing);
        }
    }

    // Others' writes land before this one's: with one try left it still gets its turn, behind all of theirs.
    [Theory]
    [InlineData(BucketSiteTurns.Tries - 1, true)]
    [InlineData(BucketSiteTurns.Tries, false)]
    public async Task A_turn_lost_to_others_is_tried_for_a_bounded_number_of_times(int lost, bool taken)
    {
        using var end = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        List<Task> others = [];
        Task AnotherAsync()
        {
            others.Add(Instance().TakeAsync(Site, Second, gapKnown: true, end.Token));
            if (others.Count < lost) _cloud.First = ("write sites/", AnotherAsync);
            return Task.CompletedTask;
        }
        _cloud.First = ("write sites/", AnotherAsync);

        var took = Instance().TakeAsync(Site, Second, gapKnown: true, Ct);
        if (taken) await WaitedOutAsync(took, lost * 1.5 * Second, waiting: lost); // the first of the others had its turn at once

        Assert.Equal((taken, lost), (await took.WaitAsync(Hang, Ct), others.Count));
        await end.CancelAsync();
    }

    // Not taken a millisecond before `wait` has passed, and taken then; `waiting` turns are being waited for, this one included.
    private async Task WaitedOutAsync(Task<bool> took, TimeSpan wait, int waiting)
    {
        Assert.True(SpinWait.SpinUntil(() => _clock.TimersPending == waiting, Hang));
        _clock.Advance(wait - TimeSpan.FromMilliseconds(1));
        Assert.False(took.IsCompleted);
        _clock.Advance(TimeSpan.FromMilliseconds(1));
        Assert.True(await took.WaitAsync(Hang, Ct));
    }

    // Robots requests, which do not know the 5 s, hand it on; the first request that knows the site asks for less ends it.
    [Fact]
    public async Task A_gap_the_site_asked_for_holds_until_a_request_that_knows_another()
    {
        Assert.True(await Instance().TakeAsync(Site, 5 * Second, gapKnown: true, Ct));
        foreach (var (known, wait) in new[] { (false, 5.5), (false, 5.5), (true, 5.5), (true, 1.5) })
            await WaitedOutAsync(Instance().TakeAsync(Site, Second, known, Ct), wait * Second, waiting: 1);
    }

    // The far turn is refused before anything is written, so those who can wait are not put behind it.
    [Theory]
    [InlineData(0, true)]
    [InlineData(1, false)]
    public async Task A_turn_further_away_than_a_fetch_may_wait_is_refused_and_not_reserved(long ticksPast, bool taken)
    {
        Assert.True(await Instance().TakeAsync(Site, Second, gapKnown: true, Ct));
        var gap = BucketSiteTurns.MaxWait - BucketSiteTurns.Slack + TimeSpan.FromTicks(ticksPast);

        var took = Instance().TakeAsync(Site, gap, gapKnown: true, Ct);
        await RunAsync(TimeSpan.FromSeconds(10), took);

        Assert.Equal((taken, taken ? 2 : 1), (await took, _cloud.Landed.Count(l => l.StartsWith("write", StringComparison.Ordinal))));
    }

    private async Task StoredAsync(string turn) => Assert.NotNull(await new ObjectBucket(_cloud.Api(), Settings.Bucket).WriteAsync(
        "sites/" + Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(Site))), Encoding.UTF8.GetBytes(turn), over: null, Ct));

    private static string TurnOf(DateTimeOffset until, string gap) => $$"""{"Until":"{{until:O}}","Gap":"{{gap}}","By":"00000000-0000-0000-0000-000000000001"}""";

    public static TheoryData<string> NoTurns => new()
    {
        "not JSON",
        "null",
        TurnOf(DateTimeOffset.MaxValue, "00:00:01"),
        TurnOf(T0, "10675199.02:48:05.4775807"),
    };

    // Written over, so the site is asked at once and its next turn is a gap after this one.
    [Theory]
    [MemberData(nameof(NoTurns))]
    public async Task An_object_that_no_instance_can_have_written_does_not_block_its_site(string stored)
    {
        await StoredAsync(stored);

        Assert.True(await Instance().TakeAsync(Site, Second, gapKnown: false, Ct).WaitAsync(Hang, Ct));
        await WaitedOutAsync(Instance().TakeAsync(Site, Second, gapKnown: true, Ct), 1.5 * Second, waiting: 1);
    }

    // Up to three minutes ahead it may be a turn by a clock that is ahead: refused as any far turn is, and left as it stands.
    [Theory]
    [InlineData(0, false)]
    [InlineData(1, true)]
    public async Task A_turn_far_ahead_is_kept_as_long_as_an_instance_can_have_reserved_it(long ticksPast, bool taken)
    {
        await StoredAsync(TurnOf(T0 + TimeSpan.FromMinutes(3) + TimeSpan.FromTicks(ticksPast), "00:00:01"));

        Assert.Equal(taken, await Instance().TakeAsync(Site, Second, gapKnown: true, Ct).WaitAsync(Hang, Ct));
        Assert.Equal(taken ? 2 : 1, _cloud.Landed.Count(l => l.StartsWith("write", StringComparison.Ordinal)));
    }

    [Fact]
    public async Task A_stopped_instance_costs_only_the_turn_it_had_reserved()
    {
        Assert.True(await Instance().TakeAsync(Site, Second, gapKnown: true, Ct));
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        var stopped = Instance().TakeAsync(Site, Second, gapKnown: true, stop.Token); // its turn is at 1.5 s
        await stop.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => stopped);

        await WaitedOutAsync(Instance().TakeAsync(Site, Second, gapKnown: true, Ct), 3 * Second, waiting: 1);
    }

    [Fact]
    public async Task A_site_s_object_is_named_by_its_hash_and_carries_the_time_its_deletion_counts_from()
    {
        Assert.True(await Instance().TakeAsync("News.example.test:8080", Second, gapKnown: true, Ct));

        var name = Assert.Single(_cloud.Names);
        Assert.Equal("sites/" + Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes("news.example.test:8080"))), name);
        Assert.Equal(T0 + BucketSiteTurns.Slack, DateTimeOffset.Parse(_cloud.CustomTimeOf(name)!, System.Globalization.CultureInfo.InvariantCulture));
    }

    // ---- The bucket answers nothing, or refuses ----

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

    // ---- The fetcher ----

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

    // b's robots.txt request comes before b can know the Crawl-delay; it keeps it from a's request, and a's next from it.
    [Fact]
    public async Task A_crawl_delay_one_fetcher_knows_holds_for_another_s_robots_request_too()
    {
        var web = new Web(_clock, "User-agent: *\nCrawl-delay: 5");
        using var a = Fetcher(web, Instance());
        using var b = Fetcher(web, Instance());

        foreach (var (fetcher, path) in new[] { (a, "/1"), (b, "/2"), (a, "/3") })
            await RunAsync(TimeSpan.FromMilliseconds(500), fetcher.GetAsync(new Uri($"https://{Site}{path}"), Ct));

        // Each turn 5 s after the end of the last one's half second of slack.
        Assert.Equal([("/robots.txt", 0), ("/1", 5.5), ("/robots.txt", 11), ("/2", 16.5), ("/3", 22)], web.Sent);
    }

    [Theory]
    [InlineData(0, "ROBOTS_UNAVAILABLE", 0)]
    [InlineData(1, "UNREACHABLE", 1)]
    public async Task Without_its_turn_a_request_is_not_sent_and_the_fetch_is_transient(int granted, string problem, int sent)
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

    // The composed fetcher asks the registered turns: refused here, so no request leaves the process.
    [Fact]
    public async Task The_composed_fetcher_takes_the_registered_turns()
    {
        var turns = new Granted(0);
        var services = new ServiceCollection();
        services.AddPageReading();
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

    /// <summary>One site's web, noting when each request came.</summary>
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

    /// <summary>The manual clock without the requests' time limits, so a pending timer is a delay being waited out.</summary>
    private sealed class DelaysOnly(ManualTimeProvider inner) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => inner.GetUtcNow();

        public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period) =>
            inner.CreateTimer(callback, state, dueTime == PoliteFetcher.RequestTimeout ? Timeout.InfiniteTimeSpan : dueTime, period);
    }
}

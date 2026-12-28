using System.Net;
using Aml.Infra.PublicTextReading.Web.Fetch;

namespace Aml.Tests.Architecture.PublicTextReading;

[Architecture(typeof(PoliteFetcher))]
public class PoliteFetcherCancellationTests
{
    private static readonly TimeSpan Hang = TimeSpan.FromSeconds(10);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Cancelling_a_fetch_waiting_for_its_site_ends_the_wait_and_frees_nothing_it_did_not_hold()
    {
        var web = new HeldSites(HeldSites.Default);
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
        var clock = new SiteClock();
        var web = new HeldSites(HeldSites.Default);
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

    [Theory]
    [InlineData("/page", "UNREACHABLE")]
    [InlineData("/robots.txt", "ROBOTS_UNAVAILABLE")]
    public async Task A_body_that_drips_past_the_request_limit_ends_as_timed_out(string drippingPath, string problem)
    {
        var clock = new SiteClock();
        var body = new DrippingBody();
        using var fetcher = new PoliteFetcher("test-agent", TimeSpan.Zero, WebStub.Dns(), new DripWeb(drippingPath, body), clock);
        var got = fetcher.GetAsync(new Uri("https://a.example.test/page"), Ct);
        await body.Reading.Task.WaitAsync(Hang, Ct);

        clock.Advance(PoliteFetcher.RequestTimeout - TimeSpan.FromTicks(1));
        Assert.False(got.IsCompleted);
        clock.Advance(TimeSpan.FromTicks(1));

        var result = await got.WaitAsync(Hang, Ct);
        Assert.Equal(((Fetched?)null, (string?)problem, true), (result.Page, result.Problem, result.Retryable));
    }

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

    private sealed class DripWeb(string drippingPath, DrippingBody body) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var path = request.RequestUri!.AbsolutePath;
            var robots = path == "/robots.txt";
            var whole = robots ? "" : "<p>x</p>";
            HttpContent content = path == drippingPath ? new StreamContent(body) : new StringContent(whole);
            content.Headers.ContentType = new(robots ? "text/plain" : "text/html");
            var status = robots && path != drippingPath ? HttpStatusCode.NotFound : HttpStatusCode.OK;
            return Task.FromResult(new HttpResponseMessage(status) { RequestMessage = request, Content = content });
        }
    }
}

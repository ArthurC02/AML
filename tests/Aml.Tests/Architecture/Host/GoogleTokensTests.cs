using System.Net;
using System.Text;
using Aml.Infra.GoogleCloud;

namespace Aml.Tests.Architecture.Host;

/// <summary>A token is kept until shortly before it expires, obtained once for all who wait, and a failure is
/// <see cref="GoogleApiException"/> that quotes no token and no answer.</summary>
[Architecture(typeof(GoogleTokens), typeof(MetadataTokens), typeof(FederationTokens))]
public class GoogleTokensTests
{
    private static readonly DateTimeOffset T0 = new(2026, 12, 24, 0, 0, 0, TimeSpan.Zero);

    private static HttpResponseMessage Json(string json, HttpStatusCode status = HttpStatusCode.OK) =>
        new(status) { Content = new StringContent(json, Encoding.UTF8, "application/json") };

    private static HttpResponseMessage Access(int n) => Json($$"""{"access_token":"t{{n}}","expires_in":3600}""");

    [Fact]
    public async Task An_access_token_is_kept_until_three_minutes_before_it_expires()
    {
        var ct = TestContext.Current.CancellationToken;
        var clock = new ManualTimeProvider(T0);
        var n = 0;
        using var server = new PlatformStub(_ => Access(++n));
        using var tokens = new MetadataTokens(new HttpClient(server), clock);

        Assert.Equal("t1", await tokens.AccessAsync(ct));
        clock.Advance(TimeSpan.FromMinutes(57) - TimeSpan.FromSeconds(1));
        Assert.Equal("t1", await tokens.AccessAsync(ct));
        clock.Advance(TimeSpan.FromSeconds(1));
        Assert.Equal("t2", await tokens.AccessAsync(ct));
        Assert.Equal(2, n);
    }

    [Fact]
    public async Task An_identity_token_is_kept_by_its_audience_until_its_own_expiry_nears()
    {
        var ct = TestContext.Current.CancellationToken;
        var clock = new ManualTimeProvider(T0);
        var n = 0;
        using var server = new PlatformStub(_ => Json(TestJwt.Expiring(clock.GetUtcNow().AddMinutes(30), $"s{++n}")));
        using var tokens = new MetadataTokens(new HttpClient(server), clock);

        var first = await tokens.IdentityAsync("https://a.test", ct);
        Assert.NotEqual(first, await tokens.IdentityAsync("https://b.test", ct));
        clock.Advance(TimeSpan.FromMinutes(27) - TimeSpan.FromSeconds(1));
        Assert.Equal(first, await tokens.IdentityAsync("https://a.test", ct));
        Assert.Equal(2, n);
        clock.Advance(TimeSpan.FromSeconds(1));
        Assert.NotEqual(first, await tokens.IdentityAsync("https://a.test", ct));
        Assert.Equal(3, n);
    }

    [Fact]
    public async Task Callers_at_once_share_one_request_and_one_s_cancellation_is_its_own()
    {
        var answer = new TaskCompletionSource<HttpResponseMessage>(TaskCreationOptions.RunContinuationsAsynchronously);
        using var server = new PlatformStub((_, _) => answer.Task);
        using var tokens = new MetadataTokens(new HttpClient(server), new ManualTimeProvider(T0));
        using var cancel = new CancellationTokenSource();

        var first = tokens.AccessAsync(cancel.Token);
        var others = await Task.WhenAll(Enumerable.Range(0, 20).Select(_ => Task.Run(() => Task.FromResult(tokens.AccessAsync(CancellationToken.None)))));
        await cancel.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => first);
        answer.SetResult(Access(1));

        Assert.All(await Task.WhenAll(others.Select(o => o)), t => Assert.Equal("t1", t));
        Assert.Single(server.Sent);
    }

    public static TheoryData<string, int, string, string> Refusals => new()
    {
        { "refused", 403, "SECRET", "Google answered 403." },
        { "no service account", 404, "SECRET", "Google answered 404." },
        { "not JSON", 200, "SECRET", "Google's answer holds no token this host can read." },
        { "no token", 200, """{"note":"SECRET"}""", "Google's answer holds no token this host can read." },
        { "a token of another kind", 200, """{"access_token":["SECRET"],"expires_in":3600}""", "Google's answer holds no token this host can read." },
        { "a token no header carries", 200, """{"access_token":"SECRET\n","expires_in":3600}""", "Google's answer holds no token this host can read." },
        { "an empty token", 200, """{"access_token":"","expires_in":3600}""", "Google's answer holds no token this host can read." },
        { "no expiry", 200, """{"access_token":"SECRET"}""", "Google's answer holds no token this host can read." },
        { "an expiry out of range", 200, """{"access_token":"SECRET","expires_in":99999999999}""", "Google's answer holds no token this host can read." },
        { "over the size read", 200, "SECRET" + new string('a', 64 * 1024), "Google's answer holds no token this host can read." },
    };

    [Theory]
    [MemberData(nameof(Refusals))]
    public async Task An_access_token_not_given_fails_without_the_answer_and_is_asked_for_again(string cell, int status, string body, string message)
    {
        var ct = TestContext.Current.CancellationToken;
        var asked = 0;
        using var server = new PlatformStub(_ => ++asked == 1 ? Json(body, (HttpStatusCode)status) : Access(2));
        var clock = new ManualTimeProvider(T0);
        using var tokens = new MetadataTokens(new HttpClient(server), clock);

        var refused = tokens.AccessAsync(ct);
        clock.Advance(TimeSpan.FromMilliseconds(200)); // a retry, which none of these is worth, would now be answered
        var thrown = await Assert.ThrowsAsync<GoogleApiException>(() => refused);

        Assert.Equal(1, asked);
        Assert.True(message == thrown.Message, $"{cell}: {thrown.Message}");
        Assert.Equal(status == 200 ? null : (HttpStatusCode?)status, thrown.Status);
        Assert.DoesNotContain("SECRET", thrown.ToString(), StringComparison.Ordinal);
        Assert.Equal("t2", await tokens.AccessAsync(ct));
    }

    [Theory]
    [InlineData("SECRET")]
    [InlineData("a.SECRET!.c")]
    [InlineData("a.e30.SECRET")] // {}: no exp
    [InlineData("a.eyJleHAiOjk5OTk5OTk5OTk5OTk5OX0.SECRET")] // {"exp":99999999999999}: past every date
    public async Task An_identity_token_whose_expiry_cannot_be_read_fails_without_it(string answer)
    {
        using var server = PlatformStub.Replying(HttpStatusCode.OK, answer);
        using var tokens = new MetadataTokens(new HttpClient(server), new ManualTimeProvider(T0));

        var thrown = await Assert.ThrowsAsync<GoogleApiException>(() => tokens.IdentityAsync("https://a.test", TestContext.Current.CancellationToken));

        Assert.Equal("Google's answer holds no token this host can read.", thrown.Message);
        Assert.DoesNotContain("SECRET", thrown.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task What_may_pass_is_asked_three_times_for_one_token()
    {
        var clock = new ManualTimeProvider(T0);
        var asked = 0;
        using var server = new PlatformStub(_ => ++asked < 3 ? Json("SECRET", HttpStatusCode.ServiceUnavailable) : Access(3));
        using var tokens = new MetadataTokens(new HttpClient(server), clock);

        var token = tokens.AccessAsync(TestContext.Current.CancellationToken);
        clock.Advance(TimeSpan.FromMilliseconds(200));
        clock.Advance(TimeSpan.FromSeconds(1));

        Assert.Equal("t3", await token);
        Assert.Equal(3, asked);
    }

    /// <summary>An answer whose headers came and whose body never does.</summary>
    private sealed class Stalled : Stream
    {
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
        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken);
            return 0;
        }
    }

    // Every later caller waits for the request under way, so one that never ended would stop them all.
    [Fact]
    public async Task An_answer_that_never_ends_is_given_up_after_thirty_seconds()
    {
        var ct = TestContext.Current.CancellationToken;
        var clock = new ManualTimeProvider(T0);
        var asked = 0;
        using var server = new PlatformStub(_ => ++asked == 1 ? new HttpResponseMessage(HttpStatusCode.OK) { Content = new StreamContent(new Stalled()) } : Access(2));
        using var tokens = new MetadataTokens(new HttpClient(server), clock);

        var token = tokens.AccessAsync(ct);
        clock.Advance(TimeSpan.FromSeconds(29));
        Assert.False(token.IsCompleted);
        clock.Advance(TimeSpan.FromSeconds(1));

        Assert.Equal("Google's answer was cut off or did not come in time.", (await Assert.ThrowsAsync<GoogleApiException>(() => token)).Message);
        Assert.Equal("t2", await tokens.AccessAsync(ct));
    }

    [Fact]
    public async Task A_cluster_token_file_that_cannot_be_read_asks_google_nothing()
    {
        using var google = PlatformStub.Replying(HttpStatusCode.OK, "{}");
        using var tokens = new FederationTokens(new HttpClient(google), new ManualTimeProvider(T0),
            new FederationSettings("//iam.googleapis.com/projects/1", Path.Combine(Path.GetTempPath(), Path.GetRandomFileName(), "token"), "bank@p.x"));

        var thrown = await Assert.ThrowsAsync<GoogleApiException>(() => tokens.AccessAsync(TestContext.Current.CancellationToken));

        Assert.Equal("The file GoogleCloud:Federation:TokenFile names could not be read.", thrown.Message);
        Assert.Empty(google.Sent);
    }

}

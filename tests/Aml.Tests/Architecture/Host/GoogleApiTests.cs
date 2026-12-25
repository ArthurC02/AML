using System.Net;
using Aml.Infra.GoogleCloud;

namespace Aml.Tests.Architecture.Host;

[Architecture(typeof(GoogleApi))]
public class GoogleApiTests
{
    private sealed class Tokens : IGoogleTokens
    {
        public Task<string> AccessAsync(CancellationToken ct) => Task.FromResult("access");
        public Task<string> IdentityAsync(string audience, CancellationToken ct) => throw new NotSupportedException();
    }

    private sealed class Server(params HttpStatusCode?[] answers) : HttpMessageHandler
    {
        public List<string?> Authorizations { get; } = [];

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Authorizations.Add(request.Headers.Authorization?.ToString());
            return answers[Authorizations.Count - 1] is { } status
                ? Task.FromResult(new HttpResponseMessage(status) { Content = new StringContent("a name") })
                : throw new HttpRequestException("down");
        }
    }

    private static async Task<HttpStatusCode> Call(Server server, params HttpStatusCode[] expects)
    {
        var clock = new ManualTimeProvider(new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero));
        using var http = new HttpClient(server, disposeHandler: false);
        var call = new GoogleApi(http, new Tokens(), clock).SendAsync(() => new HttpRequestMessage(HttpMethod.Get, "https://storage.example.test/o"), CancellationToken.None, expects);
        // Everything but the waits completes at once here, so one advance a wait ends the call.
        clock.Advance(TimeSpan.FromMilliseconds(200));
        clock.Advance(TimeSpan.FromSeconds(1));
        using var answer = await call;
        return answer.StatusCode;
    }

    [Theory]
    [InlineData(null)]
    [InlineData(HttpStatusCode.RequestTimeout)]
    [InlineData(HttpStatusCode.TooManyRequests)]
    [InlineData(HttpStatusCode.ServiceUnavailable)]
    public async Task What_may_pass_is_asked_three_times_at_most(HttpStatusCode? failure)
    {
        using var recovers = new Server(failure, failure, HttpStatusCode.OK);
        Assert.Equal(HttpStatusCode.OK, await Call(recovers));
        Assert.Equal(["Bearer access", "Bearer access", "Bearer access"], recovers.Authorizations);

        using var down = new Server(failure, failure, failure);
        var thrown = await Assert.ThrowsAsync<GoogleApiException>(() => Call(down));
        Assert.Equal((failure, 3), (thrown.Status, down.Authorizations.Count));
        Assert.DoesNotContain("a name", thrown.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_refusal_is_asked_once_and_returned_only_where_expected()
    {
        using var expected = new Server(HttpStatusCode.PreconditionFailed);
        Assert.Equal(HttpStatusCode.PreconditionFailed, await Call(expected, HttpStatusCode.PreconditionFailed));

        using var refused = new Server(HttpStatusCode.PreconditionFailed);
        var thrown = await Assert.ThrowsAsync<GoogleApiException>(() => Call(refused));
        Assert.Equal((HttpStatusCode.PreconditionFailed, 1), (thrown.Status, refused.Authorizations.Count));
    }
}

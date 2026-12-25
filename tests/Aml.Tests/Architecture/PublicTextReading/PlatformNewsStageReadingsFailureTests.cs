using System.Net;
using Aml.Core.PublicTextReading;
using Aml.Core.SharedKernel;
using Aml.Infra.PublicTextReading.Platform;

namespace Aml.Tests.Architecture.PublicTextReading;

[Architecture(typeof(PlatformNewsStageReadings))]
public class PlatformNewsStageReadingsFailureTests
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(120);
    private static readonly DateTimeOffset T0 = new(2026, 12, 5, 0, 0, 0, TimeSpan.Zero);
    private static readonly DateOnly AsOf = new(2026, 12, 5);

    private static readonly NewsStageRequest[] Requests =
    [
        new("P-2", ["Prosecutors indicted Chang Wen-hua.", "A court heard the case."], ["Chang Wen-hua"]),
        new("P-1", ["Chang Wen-hua was convicted."], ["Chang Wen-hua", "CHANG WEN HUA"]),
    ];

    private static PlatformNewsStageReadings Client(PlatformStub platform, TimeProvider? clock = null, Action<int, int?, TimeSpan>? observe = null) =>
        new(PlatformStub.Client(platform), Timeout, clock ?? new ManualTimeProvider(T0), PlatformStub.KnownCode, observe);

    [Theory]
    [InlineData(HttpStatusCode.InternalServerError)]
    [InlineData(HttpStatusCode.RequestTimeout)]
    public async Task A_server_error_is_the_platform_unavailable(HttpStatusCode status)
    {
        var e = await Assert.ThrowsAsync<PlatformUnavailableException>(() =>
            Client(PlatformStub.Replying(status)).ReadAsync(Requests, AsOf, TestContext.Current.CancellationToken));

        Assert.Equal($"The platform answered {(int)status}.", e.Message);
    }

    [Theory]
    [InlineData("text/html", "<html><body>Proxy</body></html>", "the answer is not JSON")]
    [InlineData("application/json", "{\"schemaVersion\":2,", "the answer does not parse as JSON")]
    public async Task A_200_that_is_not_JSON_is_the_platform_unavailable(string mediaType, string body, string message)
    {
        var e = await Assert.ThrowsAsync<PlatformUnavailableException>(() =>
            Client(PlatformStub.Replying(HttpStatusCode.OK, body, mediaType)).ReadAsync(Requests, AsOf, TestContext.Current.CancellationToken));

        Assert.EndsWith(message + ".", e.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task JSON_of_another_shape_is_a_defect_not_unavailability()
    {
        var platform = PlatformStub.Replying(HttpStatusCode.OK, """{"schemaVersion":2,"readings":"none","digests":[]}""");

        await Assert.ThrowsAsync<InvalidDataException>(() => Client(platform).ReadAsync(Requests, AsOf, TestContext.Current.CancellationToken));
    }

    [Theory]
    [InlineData(HttpStatusCode.BadRequest)]
    [InlineData(HttpStatusCode.TemporaryRedirect)]
    public async Task A_refused_request_is_a_defect_of_the_client_not_unavailability(HttpStatusCode status)
    {
        var e = await Assert.ThrowsAsync<PlatformRequestRejectedException>(() =>
            Client(PlatformStub.Replying(status)).ReadAsync(Requests, AsOf, TestContext.Current.CancellationToken));

        Assert.Equal($"The platform refused the request with {(int)status}.", e.Message);
    }

    [Fact]
    public async Task A_platform_that_cannot_be_reached_is_unavailable()
    {
        var platform = new PlatformStub((_, _) => throw new HttpRequestException(HttpRequestError.ConnectionError, "refused"));

        var e = await Assert.ThrowsAsync<PlatformUnavailableException>(() => Client(platform).ReadAsync(Requests, AsOf, TestContext.Current.CancellationToken));

        Assert.Equal("The platform could not be reached (ConnectionError).", e.Message);
    }

    [Fact]
    public async Task A_platform_silent_past_the_timeout_is_unavailable()
    {
        var clock = new ManualTimeProvider(T0);
        var observed = new List<(int?, TimeSpan)>();
        var platform = new PlatformStub(async (_, ct) =>
        {
            await Task.Delay(System.Threading.Timeout.InfiniteTimeSpan, ct);
            return new HttpResponseMessage(HttpStatusCode.OK);
        });

        var read = Client(platform, clock, (_, status, elapsed) => observed.Add((status, elapsed))).ReadAsync(Requests, AsOf, TestContext.Current.CancellationToken);
        clock.Advance(Timeout - TimeSpan.FromSeconds(1));
        Assert.False(read.IsCompleted);
        clock.Advance(TimeSpan.FromSeconds(1));

        var e = await Assert.ThrowsAsync<PlatformUnavailableException>(() => read);
        Assert.Equal("The platform did not answer within the timeout.", e.Message);
        Assert.Equal([((int?)null, Timeout)], observed);
    }

    [Fact]
    public async Task The_caller_s_cancellation_cancels_the_request_and_throws_as_a_cancellation()
    {
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        var sent = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var platform = new PlatformStub(async (_, ct) =>
        {
            sent.TrySetResult();
            await Task.Delay(System.Threading.Timeout.InfiniteTimeSpan, ct);
            return new HttpResponseMessage(HttpStatusCode.OK);
        });

        var read = Client(platform).ReadAsync(Requests, AsOf, cts.Token);
        await sent.Task.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);
        await cts.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => read);
    }
}

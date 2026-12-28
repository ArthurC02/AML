using System.Net;
using Aml.Core.SharedKernel;
using Aml.Infra.PublicTextReading.Platform;
using static Aml.Tests.StageReadingWire;

namespace Aml.Tests.Architecture.PublicTextReading;

[Architecture(typeof(PlatformNewsStageReadings))]
public class PlatformNewsStageReadingsFailureTests
{
    private static async Task FailsAsync<T>(PlatformStub platform, string message) where T : Exception =>
        Assert.EndsWith(message, (await Assert.ThrowsAsync<T>(() => Client(platform).AskAsync())).Message, StringComparison.Ordinal);

    [Theory]
    [InlineData(HttpStatusCode.InternalServerError)]
    [InlineData(HttpStatusCode.RequestTimeout)]
    public Task A_server_error_is_the_platform_unavailable(HttpStatusCode status) =>
        FailsAsync<PlatformUnavailableException>(PlatformStub.Replying(status), $"The platform answered {(int)status}.");

    [Theory]
    [InlineData("text/html", "<html><body>Proxy</body></html>", "the answer is not application/json.")]
    [InlineData("application/json", "{\"schemaVersion\":2,", "the answer does not parse as JSON.")]
    public Task A_200_that_is_not_JSON_is_the_platform_unavailable(string mediaType, string body, string message) =>
        FailsAsync<PlatformUnavailableException>(PlatformStub.Replying(HttpStatusCode.OK, body, mediaType), message);

    [Theory]
    [InlineData("""{"schemaVersion":2,"readings":"none","digests":[]}""", "no valid value at $.readings.")]
    [InlineData("""{"schemaVersion":3,"readings":[],"digests":[]}""", "this client reads 2 and refuses a newer one.")]
    public Task An_answer_this_client_cannot_read_is_the_platform_unavailable(string body, string message) =>
        FailsAsync<PlatformUnavailableException>(PlatformStub.Replying(HttpStatusCode.OK, body), message);

    [Theory]
    [InlineData(HttpStatusCode.BadRequest)]
    [InlineData(HttpStatusCode.TemporaryRedirect)]
    public Task A_refused_request_is_a_defect_of_the_client_not_unavailability(HttpStatusCode status) =>
        FailsAsync<PlatformRequestRejectedException>(PlatformStub.Replying(status), $"The platform refused the request with {(int)status}.");

    [Fact]
    public Task A_platform_that_cannot_be_reached_is_unavailable() =>
        FailsAsync<PlatformUnavailableException>(new PlatformStub((_, _) => throw new HttpRequestException(HttpRequestError.ConnectionError, "refused")),
            "The platform could not be reached (ConnectionError).");

    private static PlatformStub Silent(TaskCompletionSource? sent = null) => new(async (_, ct) =>
    {
        sent?.TrySetResult();
        await Task.Delay(Timeout.InfiniteTimeSpan, ct);
        return new HttpResponseMessage(HttpStatusCode.OK);
    });

    [Fact]
    public async Task A_platform_silent_past_the_timeout_is_unavailable()
    {
        var clock = new ManualTimeProvider(T0);
        var observed = new List<(int?, TimeSpan)>();

        var read = Client(Silent(), clock, (_, status, elapsed) => observed.Add((status, elapsed))).AskAsync();
        clock.Advance(Allowed - TimeSpan.FromSeconds(1));
        Assert.False(read.IsCompleted);
        clock.Advance(TimeSpan.FromSeconds(1));

        var e = await Assert.ThrowsAsync<PlatformUnavailableException>(() => read);
        Assert.Equal("The platform did not answer within the timeout.", e.Message);
        Assert.Equal([((int?)null, Allowed)], observed);
    }

    [Fact]
    public async Task The_caller_s_cancellation_cancels_the_request_and_throws_as_a_cancellation()
    {
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        var sent = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        var read = Client(Silent(sent)).ReadAsync(Requests, new(2026, 12, 5), cts.Token);
        await sent.Task.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);
        await cts.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => read);
    }
}

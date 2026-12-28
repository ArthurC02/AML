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
    [InlineData("text/html", "<html><body>Proxy</body></html>", "the answer is not application/x-ndjson.")]
    [InlineData("application/x-ndjson", "{\"item\":", "the answer does not parse as JSON.")]
    [InlineData("application/x-ndjson", """{"item":"0","reading":"none"}""", "no valid value at $.reading.")]
    [InlineData("application/x-ndjson", "null", "no valid value at $.")]
    public Task A_200_this_client_cannot_read_is_the_platform_unavailable(string mediaType, string body, string message) =>
        FailsAsync<PlatformUnavailableException>(PlatformStub.Replying(HttpStatusCode.OK, body, mediaType), message);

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
    public async Task A_platform_that_writes_no_line_within_the_idle_bound_is_unavailable()
    {
        var clock = new ManualTimeProvider(T0);
        var observed = new List<(int?, TimeSpan)>();

        var read = Client(Silent(), clock, (_, status, elapsed) => observed.Add((status, elapsed))).AskAsync();
        clock.Advance(PlatformDocuments.IdleBound - TimeSpan.FromSeconds(1));
        Assert.False(read.IsCompleted);
        clock.Advance(TimeSpan.FromSeconds(1));

        var e = await Assert.ThrowsAsync<PlatformUnavailableException>(() => read);
        Assert.Equal("The platform did not answer within the timeout.", e.Message);
        Assert.Equal([((int?)null, PlatformDocuments.IdleBound)], observed);
    }

    [Fact]
    public async Task An_item_is_given_as_its_line_comes_and_the_whole_read_ends_at_the_timeout()
    {
        var ct = TestContext.Current.CancellationToken;
        var (lines, clock) = (new LineStream(), new ManualTimeProvider(T0));
        await using var read = Client(new StreamedAnswer(lines), clock).ReadAsync(Requests, AsOf, ct).GetAsyncEnumerator(ct);
        var first = read.MoveNextAsync().AsTask();
        await lines.WriteAsync(First);
        Assert.True(await first);
        Assert.Equal("P-2", read.Current.ReadingKey);
        clock.Advance(Allowed - TimeSpan.FromSeconds(1));

        var next = read.MoveNextAsync().AsTask();
        Assert.False(next.IsCompleted);
        clock.Advance(TimeSpan.FromSeconds(1));

        Assert.Equal("The platform's answer was cut off or did not go on within its bounds.", (await Assert.ThrowsAsync<PlatformUnavailableException>(() => next)).Message);
    }

    [Fact]
    public async Task The_caller_s_cancellation_cancels_the_request_and_throws_as_a_cancellation()
    {
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        var sent = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        var read = Client(Silent(sent)).ReadAsync(Requests, AsOf, cts.Token).AllAsync();
        await sent.Task.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);
        await cts.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => read);
    }
}

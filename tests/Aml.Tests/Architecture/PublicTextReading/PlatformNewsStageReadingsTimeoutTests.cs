using System.Net;
using Aml.Core.PublicTextReading;
using Aml.Core.SharedKernel;
using Aml.Infra.PublicTextReading.Platform;

namespace Aml.Tests.Architecture.PublicTextReading;

/// <summary>The bank side's client of readText (platform-contract.md): a platform silent past the timeout, and the caller's cancellation.</summary>
[Architecture(typeof(PlatformNewsStageReadings))]
public class PlatformNewsStageReadingsTimeoutTests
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

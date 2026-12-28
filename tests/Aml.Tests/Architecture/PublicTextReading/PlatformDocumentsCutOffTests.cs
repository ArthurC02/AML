using Aml.Core.SharedKernel;
using Aml.Infra.PublicTextReading.Platform;
using static Aml.Tests.PlatformDocumentWire;

namespace Aml.Tests.Architecture.PublicTextReading;

[Architecture(typeof(PlatformDocuments))]
public class PlatformDocumentsCutOffTests
{
    private sealed class FailsWhenCancelled(Exception failure) : ReadOnlyStream
    {
        public TaskCompletionSource Reading { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            Reading.TrySetResult();
            await Task.Delay(Timeout.Infinite, cancellationToken).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
            throw failure;
        }
    }

    [Theory]
    [InlineData(typeof(IOException))]
    [InlineData(typeof(HttpRequestException))]
    public async Task A_transport_failure_as_a_bound_passes_is_unavailability(Type failure)
    {
        var ct = TestContext.Current.CancellationToken;
        var clock = new ManualTimeProvider(T0);
        var body = new FailsWhenCancelled((Exception)Activator.CreateInstance(failure, "the connection was reset")!);

        var next = Client(new StreamedAnswer(body), clock).GetAllAsync([Id], TimeSpan.Zero, ct).ToListAsync(ct).AsTask();
        await body.Reading.Task.WaitAsync(ct);
        clock.Advance(PlatformDocuments.IdleBound);

        Assert.IsType(failure, (await Assert.ThrowsAsync<PlatformUnavailableException>(() => next)).InnerException);
    }

    [Fact]
    public async Task The_caller_s_cancellation_passes_as_itself()
    {
        using var cancel = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);

        var next = Client(new StreamedAnswer(new LineStream())).GetAllAsync([Id], TimeSpan.Zero, cancel.Token).ToListAsync(cancel.Token).AsTask();
        await cancel.CancelAsync();

        Assert.IsNotType<PlatformUnavailableException>(await Assert.ThrowsAnyAsync<OperationCanceledException>(() => next));
    }
}

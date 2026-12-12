using System.Text;
using Aml.Core.Search;
using Aml.Services.Search;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Aml.Tests.Architecture.Search;

/// <summary>
/// searchWeb on the platform's host (platform-contract.md): the caller's cancellation cancels the provider's call. The
/// provider is a fake.
/// </summary>
[Architecture(typeof(SearchService))]
public sealed class PlatformSearchApiCancellationTests
{
    private const string Name = "司徒標記";

    /// <summary>Records what it is asked and answers it, or throws what it is given; with <paramref name="wait"/>, first waits on
    /// it with the call's cancellation.</summary>
    private sealed class FakeProvider(Func<WebSearchAnswer> answer, Func<CancellationToken, Task>? wait = null) : IWebSearch
    {
        public System.Collections.Concurrent.ConcurrentQueue<(string Query, int Count)> Asked { get; } = new();
        public string Provider => "fake";

        public async Task<WebSearchAnswer> SearchAsync(string query, int count, CancellationToken ct)
        {
            Asked.Enqueue((query, count));
            if (wait is not null) await wait(ct);
            return answer();
        }
    }

    private static StringContent Json(string body, string mediaType = "application/json") => new(body, Encoding.UTF8, mediaType);

    private static PlatformHost Platform(IWebSearch? provider, ILoggerProvider? log = null, params (string Key, string Value)[] settings) =>
        new(s =>
        {
            if (provider is not null) s.AddSingleton(provider);
            if (log is not null) s.AddSingleton(log);
        }, log is null ? "Warning" : "Trace", "Development", settings);

    // The caller who stops waiting cancels the provider's call: the platform does not finish a search nobody reads.
    [Fact]
    public async Task The_caller_s_cancellation_cancels_the_provider_s_call()
    {
        var ct = TestContext.Current.CancellationToken;
        var asked = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var cancelled = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var provider = new FakeProvider(() => new WebSearchAnswer([]), async call =>
        {
            using var _ = call.Register(() => cancelled.TrySetResult());
            asked.SetResult();
            await Task.Delay(System.Threading.Timeout.InfiniteTimeSpan, call);
        });
        await using var host = Platform(provider);
        using var client = host.CreateClient();
        using var caller = CancellationTokenSource.CreateLinkedTokenSource(ct);

        var call = client.PostAsync("/v1/searches", Json($$"""{"query":"{{Name}}","count":10}"""), caller.Token);
        await asked.Task.WaitAsync(TimeSpan.FromSeconds(30), ct);
        await caller.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => call);
        await cancelled.Task.WaitAsync(TimeSpan.FromSeconds(30), ct);
    }
}

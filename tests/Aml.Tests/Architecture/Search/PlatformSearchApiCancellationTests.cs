using System.Text;
using Aml.Core.Search;
using Aml.Services.Search;
using Microsoft.Extensions.DependencyInjection;

namespace Aml.Tests.Architecture.Search;

[Architecture(typeof(SearchService))]
public sealed class PlatformSearchApiCancellationTests
{
    private sealed class FakeProvider(Func<CancellationToken, Task> wait) : IWebSearch
    {
        public string Provider => "fake";

        public async Task<WebSearchAnswer> SearchAsync(string query, int count, CancellationToken ct)
        {
            await wait(ct);
            return new WebSearchAnswer([]);
        }
    }

    [Fact]
    public async Task The_caller_s_cancellation_cancels_the_provider_s_call()
    {
        var ct = TestContext.Current.CancellationToken;
        var asked = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var cancelled = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var provider = new FakeProvider(async call =>
        {
            using var _ = call.Register(() => cancelled.TrySetResult());
            asked.SetResult();
            await Task.Delay(System.Threading.Timeout.InfiniteTimeSpan, call);
        });
        await using var host = new PlatformHost(s => s.AddSingleton<IWebSearch>(provider), "Warning", "Development");
        using var client = host.CreateClient();
        using var caller = CancellationTokenSource.CreateLinkedTokenSource(ct);

        var call = client.PostAsync("/v1/searches", new StringContent("""{"query":"q","count":10}""", Encoding.UTF8, "application/json"), caller.Token);
        await asked.Task.WaitAsync(TimeSpan.FromSeconds(30), ct);
        await caller.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => call);
        await cancelled.Task.WaitAsync(TimeSpan.FromSeconds(30), ct);
    }
}

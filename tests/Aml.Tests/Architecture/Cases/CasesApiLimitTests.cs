using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Aml.Services.Cases;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;

namespace Aml.Tests.Architecture.Cases;

[Architecture(typeof(CaseService))]
public sealed class CasesApiLimitTests(ApiHost api) : IClassFixture<ApiHost>
{
    [Fact]
    public async Task Workbooks_past_the_concurrency_limit_are_refused_with_429_and_other_endpoints_are_not()
    {
        var ct = TestContext.Current.CancellationToken;
        // One permit and no queue; the Case store holds the first request until the test opens it.
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var open = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await using var limited = api.WithWebHostBuilder(b => b
            .UseSetting("Api:WorkbookConcurrency", "1").UseSetting("Api:WorkbookQueue", "0")
            .ConfigureTestServices(s => s.AddSingleton<Services.Ports.ICaseStore>(sp =>
            {
                var proxy = System.Reflection.DispatchProxy.Create<Services.Ports.ICaseStore, Gated>();
                var gate = (Gated)(object)proxy;
                (gate.Inner, gate.Entered, gate.Open) = (ActivatorUtilities.CreateInstance<Infra.Cases.Persistence.CaseStore>(sp), entered, open);
                return proxy;
            })));
        using var client = limited.CreateClient();

        var held = client.GetAsync("/api/cases/unknown/workbook", ct);
        try
        {
            await entered.Task.WaitAsync(TimeSpan.FromSeconds(30), ct);
            using var refused = await client.GetAsync("/api/cases/unknown/workbook", ct);
            Assert.Equal(HttpStatusCode.TooManyRequests, refused.StatusCode);
            Assert.Equal(["1"], refused.Headers.GetValues("Retry-After"));
            var problem = await refused.Content.ReadFromJsonAsync<JsonElement>(ct);
            Assert.Equal(("/api/codes/HTTP_ERROR", 429), (problem.GetProperty("type").GetString(), problem.GetProperty("status").GetInt32()));
            Assert.Contains("Retry-After", problem.GetProperty("fix").GetString(), StringComparison.Ordinal);
            using var other = await client.GetAsync("/api/codes/HTTP_ERROR", ct);
            Assert.Equal(HttpStatusCode.OK, other.StatusCode);
        }
        finally
        {
            open.TrySetResult(); // a failed assertion must not leave the held request hanging the host's disposal
        }
        using var first = await held;
        Assert.Equal(HttpStatusCode.NotFound, first.StatusCode);
        using var again = await client.GetAsync("/api/cases/unknown/workbook", ct);
        Assert.Equal(HttpStatusCode.NotFound, again.StatusCode);
    }

    /// <summary>A Case store whose GetAsync says it was entered, then waits until <see cref="Open"/> is set.</summary>
    public class Gated : System.Reflection.DispatchProxy
    {
        internal Services.Ports.ICaseStore Inner { get; set; } = null!;
        internal TaskCompletionSource Entered { get; set; } = null!;
        internal TaskCompletionSource Open { get; set; } = null!;

        protected override object? Invoke(System.Reflection.MethodInfo? targetMethod, object?[]? args) =>
            targetMethod!.Name == nameof(Services.Ports.ICaseStore.GetAsync) ? HeldAsync(targetMethod, args) : targetMethod.Invoke(Inner, args);

        private async Task<Core.Cases.State.CaseRecord?> HeldAsync(System.Reflection.MethodInfo targetMethod, object?[]? args)
        {
            Entered.TrySetResult();
            await Open.Task;
            return await (Task<Core.Cases.State.CaseRecord?>)targetMethod.Invoke(Inner, args)!;
        }
    }
}

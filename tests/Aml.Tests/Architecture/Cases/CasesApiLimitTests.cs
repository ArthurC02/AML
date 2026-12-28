using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Aml.Services.Cases;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;

namespace Aml.Tests.Architecture.Cases;

[Architecture(typeof(CaseService))]
public sealed class CasesApiLimitTests(ApiHost api) : IClassFixture<ApiHost>
{
    [Fact]
    public async Task Reports_past_the_concurrency_limit_are_refused_with_429_and_other_endpoints_are_not()
    {
        var ct = TestContext.Current.CancellationToken;
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var open = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await using var limited = OneReportAtATime(entered, open);
        using var client = limited.CreateClient();

        var held = client.GetAsync("/api/v1/cases/unknown/report", ct);
        try
        {
            await entered.Task.WaitAsync(TimeSpan.FromSeconds(30), ct);
            await OnlyAReportIsRefusedAsync(client, ct);
        }
        finally
        {
            open.TrySetResult();
        }
        using var first = await held;
        Assert.Equal(HttpStatusCode.NotFound, first.StatusCode);
        using var again = await client.GetAsync("/api/v1/cases/unknown/report", ct);
        Assert.Equal(HttpStatusCode.NotFound, again.StatusCode);
    }

    private WebApplicationFactory<Program> OneReportAtATime(TaskCompletionSource entered, TaskCompletionSource open) => api.WithWebHostBuilder(b => b
        .UseSetting("Api:ReportConcurrency", "1").UseSetting("Api:ReportQueue", "0")
        .ConfigureTestServices(s => s.AddSingleton<Services.Ports.ICaseStore>(sp =>
        {
            var proxy = System.Reflection.DispatchProxy.Create<Services.Ports.ICaseStore, Gated>();
            var gate = (Gated)(object)proxy;
            (gate.Inner, gate.Entered, gate.Open) = (ActivatorUtilities.CreateInstance<Infra.Cases.Persistence.CaseStore>(sp), entered, open);
            return proxy;
        })));

    private static async Task OnlyAReportIsRefusedAsync(HttpClient client, CancellationToken ct)
    {
        using var refused = await client.GetAsync("/api/v1/cases/unknown/report", ct);
        Assert.Equal(HttpStatusCode.TooManyRequests, refused.StatusCode);
        Assert.Equal(["1"], refused.Headers.GetValues("Retry-After"));
        var problem = await refused.Content.ReadFromJsonAsync<JsonElement>(ct);
        Assert.Equal(("/api/v1/codes/HTTP_ERROR", 429), (problem.GetProperty("type").GetString(), problem.GetProperty("status").GetInt32()));
        Assert.Contains("Retry-After", problem.GetProperty("fix").GetString(), StringComparison.Ordinal);
        using var other = await client.GetAsync("/api/v1/codes/HTTP_ERROR", ct);
        Assert.Equal(HttpStatusCode.OK, other.StatusCode);
    }

    public class Gated : System.Reflection.DispatchProxy
    {
        internal Services.Ports.ICaseStore Inner { get; set; } = null!;
        internal TaskCompletionSource Entered { get; set; } = null!;
        internal TaskCompletionSource Open { get; set; } = null!;

        protected override object? Invoke(System.Reflection.MethodInfo? targetMethod, object?[]? args) =>
            targetMethod!.Name == nameof(Services.Ports.ICaseStore.GetStandingAsync) ? HeldAsync(targetMethod, args) : targetMethod.Invoke(Inner, args);

        private async Task<Core.Cases.State.CaseStanding?> HeldAsync(System.Reflection.MethodInfo targetMethod, object?[]? args)
        {
            Entered.TrySetResult();
            await Open.Task;
            return await (Task<Core.Cases.State.CaseStanding?>)targetMethod.Invoke(Inner, args)!;
        }
    }
}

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

    [Fact]
    public async Task A_re_analysis_whose_revision_is_taken_at_every_attempt_answers_409_revision_conflict()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var contended = api.WithWebHostBuilder(b => b
            .ConfigureTestServices(s => s.AddSingleton<Services.Ports.ICaseStore>(sp =>
            {
                var proxy = System.Reflection.DispatchProxy.Create<Services.Ports.ICaseStore, TakenAfterFirst>();
                ((TakenAfterFirst)(object)proxy).Inner = ActivatorUtilities.CreateInstance<Infra.Cases.Persistence.CaseStore>(sp);
                return proxy;
            })));
        using var client = contended.CreateClient();
        var files = GoldenCaseFiles.Read("GC-11");
        using var created = await client.PostAsJsonAsync("/api/v1/cases", new { subjectRef = "s-contended", triggerEventId = "e-contended", files }, ct);
        var caseId = (await created.Content.ReadFromJsonAsync<JsonElement>(ct)).GetProperty("caseId").GetString();
        using var form = new MultipartFormDataContent();
        foreach (var (name, text) in files) form.Add(new StringContent(text), "files", name);

        using var refused = await client.PostAsync($"/api/v1/cases/{caseId}/analyses", form, ct);

        var problem = await refused.Content.ReadFromJsonAsync<JsonElement>(ct);
        Assert.Equal((HttpStatusCode.Conflict, "/api/v1/codes/REVISION_CONFLICT", "案件版次衝突"),
            (refused.StatusCode, problem.GetProperty("type").GetString(), problem.GetProperty("title").GetString()));
        Assert.Contains("again", problem.GetProperty("fix").GetString(), StringComparison.Ordinal);
    }

    public class TakenAfterFirst : System.Reflection.DispatchProxy
    {
        private int _writes;

        internal Services.Ports.ICaseStore Inner { get; set; } = null!;

        protected override object? Invoke(System.Reflection.MethodInfo? targetMethod, object?[]? args) =>
            targetMethod!.Name == nameof(Services.Ports.ICaseStore.AcceptAnalysisAsync) && Interlocked.Increment(ref _writes) > 1
                ? Task.FromResult(false)
                : targetMethod.Invoke(Inner, args);
    }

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

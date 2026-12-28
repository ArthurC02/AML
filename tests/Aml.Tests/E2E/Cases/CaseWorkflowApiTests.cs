using System.Net.Http.Json;
using System.Text.Json.Nodes;
using Aml.Core.Cases.State;
using Aml.Core.Search;
using Aml.Services.Cases.CaseJobs;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;

namespace Aml.Tests.E2E.Cases;

[EndToEnd(typeof(CaseWorkflow), typeof(CaseAdvanceJob))]
public sealed class CaseWorkflowApiTests(ApiHost api) : IClassFixture<ApiHost>
{
    private const string Name = "司徒標記";

    private readonly FakeWebSearch _web = FakeWebSearch.Finding();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static async Task<JsonNode> SettledAsync(HttpClient client, string listBirthDate)
    {
        var files = ListSearchFiles.Case(Name, tableRows: ["7001"]);
        files[ListSearchFiles.FileName("7001")] = ListSearchFiles.Profile("7001", [Name], [], dob: listBirthDate);
        var caseId = await client.PostAsJsonAsync("/api/v1/cases", new { subjectRef = "s-flow", triggerEventId = "e-" + listBirthDate, files }, Ct).CreatedIdAsync();
        return await client.UntilAsync($"/api/v1/cases/{caseId}?view=summary", s => s.At("progress/state") is "FINISHED" && (s.At("progress/step") is "DECIDED" || s.At("webSearch/status") is "COMPLETED"));
    }

    private WebApplicationFactory<Program> Bank(HttpMessageInvoker platform) =>
        api.OnPlatform(new PlatformStub(async (r, stop) => LookupsApiTests.Collected(r) ?? await platform.SendAsync(r, stop)), ("CaseWorkflow:Automatic", "true"));

    [Fact]
    public async Task An_open_case_is_looked_up_then_searched_without_being_asked_and_a_decided_one_neither()
    {
        await using var platform = new PlatformHost(s => s.AddSingleton<IWebSearch>(_web));
        using var calls = new HttpMessageInvoker(platform.Server.CreateHandler());
        await using var bank = Bank(calls);
        using var client = bank.CreateClient();

        var decided = await SettledAsync(client, "2001/2/3");
        Assert.Equal(("DECIDED", false, false), (decided.At("progress/step"), decided.AsObject().ContainsKey("judgmentLookup"), decided.AsObject().ContainsKey("webSearch")));
        Assert.Empty(_web.Queries);

        var open = await SettledAsync(client, "1981/5/20");
        Assert.Equal(("LEFT_TO_REVIEWER", "COMPLETED", "COMPLETED"), (open.At("progress/step"), open.At("judgmentLookup/status"), open.At("webSearch/status")));
        Assert.NotEmpty(_web.Queries);
    }
}

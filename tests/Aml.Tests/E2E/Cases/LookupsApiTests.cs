using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Aml.Core.Cases.JudgmentLookups;
using Aml.Core.Cases.State;
using Aml.Core.PublicTextReading.Documents;
using Aml.Core.SharedKernel;
using Aml.Services.Cases.CaseJobs;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Aml.Tests.E2E.Cases;

[EndToEnd(typeof(CaseLookupJob))]
public sealed class LookupsApiTests(ApiHost api) : IClassFixture<ApiHost>
{
    private const string Name = "司徒標記";

    private static readonly DocumentRecord Judgment = DocumentLookups.Judgment($"被告{Name}涉嫌詐欺，遭起訴。") with { PublishedOnSource = PublicationSource.Missing };

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    internal static HttpResponseMessage? Collected(HttpRequestMessage request) => request.RequestUri!.AbsolutePath switch
    {
        "/v1/lookups" => Answer("application/json", Json(new LookupPersonsResponse(1, true, [], FakeJudgmentLookup.Covered,
            [new(Judgment with { Text = null, Persons = null, OtherEvents = null }, Judgment.Persons![0])], 0))),
        "/v1/documents/lookup" => Answer(GetDocumentsRequest.MediaType,
            $$"""{"schemaVersion":2,"documentId":"{{Judgment.DocumentId}}","document":{{Json(Judgment)}}}""" + "\n" + """{"schemaVersion":2,"end":true,"complete":true,"pending":[]}""" + "\n"),
        _ => null,
    };

    private static string Json<T>(T value) => JsonSerializer.Serialize(value, AmlJson.Options);

    private static HttpResponseMessage Answer(string mediaType, string body) => new(HttpStatusCode.OK) { Content = new StringContent(body, Encoding.UTF8, mediaType) };

    [Fact]
    public async Task The_lookup_of_an_open_case_is_run_and_read_back_and_no_log_line_names_the_customer()
    {
        using var log = new EveryLog();
        await using var platform = new PlatformHost();
        using var reads = new HttpMessageInvoker(platform.Server.CreateHandler());
        await using var bank = api.OnPlatform(new PlatformStub(async (r, stop) => Collected(r) ?? await reads.SendAsync(r, stop)), ("Logging:LogLevel:Default", "Trace"))
            .With(s => s.AddSingleton<ILoggerProvider>(log).AddSingleton(new CaseWorkflow(LooksUpJudgments: true, SearchesWeb: false)));
        using var client = bank.CreateClient();
        var files = ListSearchFiles.Case(Name, tableRows: ["7001"]);
        files[ListSearchFiles.FileName("7001")] = ListSearchFiles.Profile("7001", [Name], [], dob: "1981/5/20");
        var caseId = await client.AnalysedIdAsync(client.PostAsJsonAsync("/api/v1/cases", new { subjectRef = "s-lookup", triggerEventId = "e-lookup", files }, Ct));
        var lookupId = (await client.FinishedCaseAsync(caseId)).At("judgmentLookup/lookupId");

        var run = await client.GetNodeAsync($"/api/v1/cases/{caseId}/lookups/{lookupId}");
        Assert.Equal(("COMPLETED", null, "2", "true"), (run.At("status"), run.At("problem"), run.At("revision"), run.At("result/complete")));
        Assert.Equal((Judgment.JudgmentId!.Value, "true"), (run.At("result/judgments/0/judgmentId"), run.At("result/judgments/0/pinned")));
        AssertLookupIn(await client.GetNodeAsync($"/api/v1/cases/{caseId}?view=summary"));

        await client.GetAsync($"/api/v1/cases/other/lookups/{run.At("lookupId")}", Ct).JsonAsync(HttpStatusCode.NotFound);
        Assert.NotEmpty(log.Entries);
        Assert.DoesNotContain(log.Entries, l => l.Contains(Name, StringComparison.Ordinal));
    }

    private static void AssertLookupIn(JsonNode summary)
    {
        Assert.Equal(("COMPLETED", "true", "2026-12-03"),
            (summary.At("judgmentLookup/status"), summary.At("judgmentLookup/complete"), summary.At("judgmentLookup/coverage/judgments/through")));
        Assert.False(summary.AsObject().ContainsKey("webSearch"));
    }

    [Fact]
    public async Task The_operation_describes_every_code_of_a_lookup()
    {
        await using var host = api.With(_ => { });
        using var client = host.CreateClient();

        var described = (string)(await client.GetNodeAsync("/openapi/v1.json"))["paths"]!["/api/v1/cases/{caseId}/lookups/{lookupId}"]!["get"]!["description"]!;
        Assert.All(Enum.GetValues<LookupRunStatus>().Select(EnumCodes.Code).Concat(Enum.GetValues<JudgmentLookupGap>().Select(EnumCodes.Code)),
            code => Assert.Contains(code, described, StringComparison.Ordinal));
    }
}

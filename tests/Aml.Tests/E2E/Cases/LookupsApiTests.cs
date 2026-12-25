using System.Net;
using System.Text.Json;
using System.Text.Json.Nodes;
using Aml.Core.Cases;
using Aml.Core.Cases.JudgmentLookups;
using Aml.Core.PublicTextReading.Pages;
using Aml.Core.SharedKernel;
using Aml.Infra.PublicTextReading.Platform;
using Aml.Services.Cases;
using Aml.Services.Cases.CaseJobs;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Aml.Tests.E2E.Cases;

/// <summary>A Case's judgment lookup through the API (external-sources.md#the-judgment-lookup-of-a-case): the bank host with a
/// platform in memory, and one with none. Invented names.</summary>
[EndToEnd(typeof(CaseLookupJob))]
public sealed class LookupsApiTests
{
    private const string Name = "司徒標記";

    private static readonly PageRecord Judgment = Read(LookupPages.Judgment($"被告{Name}涉嫌詐欺，遭起訴。"));

    private static PageRecord Read(PageRecord page) => page with { PublishedOnSource = PublicationSource.Missing };

    // lookupPersons, then getDocuments: the one-process platform serves no lookup and holds no judgment.
    private static HttpResponseMessage? Collected(HttpRequestMessage request) => request.RequestUri!.AbsolutePath switch
    {
        "/v1/lookups" => Answer("application/json", Json(new LookupPersonsResponse(1, true, [], FakeJudgmentLookup.Covered,
            [new(Judgment with { Text = null, Persons = null, OtherEvents = null }, Judgment.Persons![0])], 0))),
        "/v1/documents/lookup" => Answer(GetDocumentsRequest.MediaType, $$"""
            {"schemaVersion":2,"pageId":"{{Judgment.PageId}}","document":{{Json(Judgment)}}}
            {"schemaVersion":2,"end":true,"complete":true,"pending":[]}

            """.ReplaceLineEndings("\n")),
        _ => null,
    };

    private static string Json<T>(T value) => JsonSerializer.Serialize(value, AmlJson.Options);

    private static HttpResponseMessage Answer(string mediaType, string body) =>
        new(HttpStatusCode.OK) { Content = new StringContent(body, System.Text.Encoding.UTF8, mediaType) };

    [Fact]
    public async Task A_lookup_is_queued_run_and_read_back_and_no_log_line_names_the_customer()
    {
        var ct = TestContext.Current.CancellationToken;
        var log = new EveryLog();
        await using var platform = new PlatformHost();
        using var reads = new HttpMessageInvoker(platform.Server.CreateHandler());
        await using var api = new ApiHost();
        await using var bank = api.WithWebHostBuilder(b =>
        {
            b.UseSetting("Platform:Url", "http://platform.test");
            b.UseSetting("Logging:LogLevel:Default", "Trace");
            b.ConfigureTestServices(s =>
            {
                s.AddHttpClient(PlatformNewsStageReadings.HttpClientName).ConfigurePrimaryHttpMessageHandler(() => new PlatformStub(async (r, stop) => Collected(r) ?? await reads.SendAsync(r, stop)));
                s.AddSingleton<ILoggerProvider>(log);
            });
        });
        using var client = bank.CreateClient();
        var files = ListSearchFiles.Case(Name);
        var service = bank.Services.GetRequiredService<CaseService>();
        var caseId = (await service.CreateAsync("s-lookup", new TriggerEventId("e-lookup"), Infra.Cases.Txt.TxtCaseReader.ReadFiles(files), ct, files)).CaseId;

        using var accepted = await client.PostAsync($"/api/v1/cases/{caseId}/lookups", null, ct);
        var queued = JsonNode.Parse(await accepted.Content.ReadAsStringAsync(ct))!;
        var location = accepted.Headers.Location!.OriginalString;
        Assert.Equal((HttpStatusCode.Accepted, "QUEUED", $"/api/v1/cases/{caseId}/lookups/{queued["lookupId"]}"), (accepted.StatusCode, (string?)queued["status"], location));

        var run = await Wait.UntilAsync(async () => JsonNode.Parse(await client.GetStringAsync(location, ct))!, r => (string?)r["status"] != "QUEUED", "the lookup's job", ct);
        Assert.Equal(("COMPLETED", null, 2), ((string?)run["status"], (string?)run["problem"], (int?)run["revision"]));
        Assert.True((bool?)run["result"]!["complete"]);
        Assert.Equal((Judgment.JudgmentId!.Value, true), ((string?)run["result"]!["judgments"]![0]!["judgmentId"], (bool?)run["result"]!["judgments"]![0]!["pinned"]));

        var summary = JsonNode.Parse(await client.GetStringAsync($"/api/v1/cases/{caseId}?view=summary", ct))!.AsObject();
        Assert.Equal(("COMPLETED", true, "2026-12-03"), ((string?)summary["judgmentLookup"]!["status"], (bool?)summary["judgmentLookup"]!["complete"],
            (string?)summary["judgmentLookup"]!["coverage"]!["judgments"]!["through"]));
        Assert.False(summary.ContainsKey("webSearch"));

        using var ofAnother = await client.GetAsync($"/api/v1/cases/other/lookups/{run["lookupId"]}", ct);
        using var unknown = await client.PostAsync("/api/v1/cases/no-such-case/lookups", null, ct);
        Assert.Equal((HttpStatusCode.NotFound, HttpStatusCode.NotFound), (ofAnother.StatusCode, unknown.StatusCode));
        Assert.NotEmpty(log.Entries);
        Assert.DoesNotContain(log.Entries, l => l.Contains(Name, StringComparison.Ordinal));
    }

    [Fact]
    public async Task A_host_without_a_platform_looks_nothing_up_and_the_operation_describes_every_code()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var host = new ApiHost();
        using var client = host.CreateClient();

        using var response = await client.PostAsync("/api/v1/cases/any-case/lookups", null, ct);

        Assert.Equal((HttpStatusCode.NotImplemented, "/api/v1/codes/LOOKUP_NOT_CONFIGURED"),
            (response.StatusCode, (string?)JsonNode.Parse(await response.Content.ReadAsStringAsync(ct))!["type"]));
        var described = (string)JsonNode.Parse(await client.GetStringAsync("/openapi/v1.json", ct))!["paths"]!["/api/v1/cases/{caseId}/lookups/{lookupId}"]!["get"]!["description"]!;
        Assert.All(Enum.GetValues<LookupRunStatus>().Select(EnumCodes.Code).Concat(Enum.GetValues<JudgmentLookupGap>().Select(EnumCodes.Code)),
            code => Assert.Contains(code, described, StringComparison.Ordinal));
    }
}

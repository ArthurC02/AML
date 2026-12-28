using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using Aml.Core.Cases.State;
using Aml.Core.Search;
using Aml.Core.SharedKernel;
using Aml.Services.Cases.CaseJobs;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Aml.Tests.E2E.Cases;

[EndToEnd(typeof(CaseSearchJob))]
public sealed class SearchesApiTests(ApiHost api) : IClassFixture<ApiHost>
{
    private const string Name = "司徒標記";

    private static readonly string[] RunKeys =
        ["searchId", "caseId", "status", "jobId", "requestedAt", "provider", "searchedAt", "completedAt", "revision", "queries", "results", "allowedHosts", "documentsNotRead"];

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task The_operation_describes_every_code_a_run_carries()
    {
        await using var host = api.With(_ => { });
        using var client = host.CreateClient();

        var get = (string)(await client.GetNodeAsync("/openapi/v1.json"))["paths"]!["/api/v1/cases/{caseId}/searches/{searchId}"]!["get"]!["description"]!;
        var codes = Enum.GetValues<SearchQueryOutcome>().Select(EnumCodes.Code).Concat(Enum.GetValues<SearchResultOutcome>().Select(EnumCodes.Code))
            .Concat(Enum.GetValues<DocumentOutcome>().Where(use => use != DocumentOutcome.NotTheArticle).Select(EnumCodes.Code)).Concat(Enum.GetValues<SearchRunStatus>().Select(EnumCodes.Code));
        Assert.DoesNotContain("DIGIT_RUN", get, StringComparison.Ordinal);
        Assert.All(codes, code => Assert.Contains(code, get, StringComparison.Ordinal));
    }

    private static IEnumerable<string> Keys(JsonNode? node) => node!.AsObject().Select(p => p.Key);

    [Fact]
    public async Task The_search_of_an_open_case_is_read_back_over_http_and_logged_without_the_name()
    {
        using var log = new EveryLog();
        await using var host = api.With(s => s.AddSite(ArticleSite.Of(ArticleSite.Indicted(Name))).AddSingleton<ILoggerProvider>(log)
            .AddSingleton<IWebSearch>(FakeWebSearch.Finding("https://news.example.test/s/1")).AddSingleton(new CaseWorkflow(LooksUpJudgments: false, SearchesWeb: true)), ("Search:Provider", "gemini"), ("Search:Gemini:ApiKey", "test-key"), ("Search:Gemini:Model", "test-model"),
            ("Search:AllowedHosts:0", "news.example.test"), ("Logging:LogLevel:Default", "Trace"));
        using var client = host.CreateClient();
        var files = ListSearchFiles.Case(Name, tableRows: ["7001"]);
        files[ListSearchFiles.FileName("7001")] = ListSearchFiles.Profile("7001", [Name], [], dob: "1981/5/20");
        var caseId = await client.AnalysedIdAsync(client.PostAsJsonAsync("/api/v1/cases", new { subjectRef = "s-search", triggerEventId = "e-search", files }, Ct));

        var searchId = (await client.FinishedCaseAsync(caseId)).At("webSearch/searchId");

        var run = await client.GetNodeAsync($"/api/v1/cases/{caseId}/searches/{searchId}");
        Assert.Equal(("COMPLETED", caseId), (run.At("status"), run.At("caseId")));
        Assert.Equal(RunKeys, Keys(run));
        Assert.Equal(["text", "keywordList", "outcome"], Keys(run["queries"]![0]));
        Assert.Equal(["query", "rank", "url", "title", "outcome", "documentId", "documentStatus", "use"], Keys(run["results"]![0]));

        await client.GetAsync($"/api/v1/cases/other-case/searches/{searchId}", Ct).JsonAsync(HttpStatusCode.NotFound);
        await Wait.UntilAsync(() => Task.FromResult(log.Entries.Any(l => l.Contains($"Search {searchId}: Completed", StringComparison.Ordinal))), seen => seen, "the completed run to be logged", Ct);
        Assert.DoesNotContain(log.Entries, l => l.Contains(Name, StringComparison.Ordinal));
    }
}

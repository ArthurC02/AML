using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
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

    private static readonly string[] QueuedKeys = ["searchId", "caseId", "status", "jobId", "batchId", "requestedAt"];
    private static readonly string[] SearchedKeys = ["provider", "searchedAt", "completedAt", "revision", "queries", "results", "allowedHosts", "documentsNotRead"];

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_host_without_a_provider_searches_nothing_and_the_operations_describe_every_code_a_run_carries()
    {
        await using var host = api.With(_ => { });
        using var client = host.CreateClient();

        Assert.Equal("/api/v1/codes/SEARCH_NOT_CONFIGURED", (await client.PostAsync("/api/v1/cases/any-case/searches", null, Ct).JsonAsync(HttpStatusCode.NotImplemented)).At("type"));

        var paths = (await client.GetNodeAsync("/openapi/v1.json"))["paths"]!;
        var get = (string)paths["/api/v1/cases/{caseId}/searches/{searchId}"]!["get"]!["description"]!;
        var post = (string)paths["/api/v1/cases/{caseId}/searches"]!["post"]!["description"]!;
        var codes = Enum.GetValues<SearchQueryOutcome>().Select(EnumCodes.Code).Concat(Enum.GetValues<SearchResultOutcome>().Select(EnumCodes.Code))
            .Concat(Enum.GetValues<DocumentOutcome>().Where(use => use != DocumentOutcome.NotTheArticle).Select(EnumCodes.Code)).Concat(Enum.GetValues<SearchRunStatus>().Select(EnumCodes.Code));
        Assert.DoesNotContain("DIGIT_RUN", get + post, StringComparison.Ordinal);
        Assert.All(codes, code => Assert.Contains(code, get, StringComparison.Ordinal));
        Assert.Contains("Search:MaxWaitMinutes", post, StringComparison.Ordinal);
    }

    private static IEnumerable<string> Keys(JsonNode? node) => node!.AsObject().Select(p => p.Key);

    [Fact]
    public async Task A_search_is_queued_and_read_back_over_http_and_logged_without_the_name()
    {
        using var log = new EveryLog();
        await using var host = api.With(s => s.AddSite(ArticleSite.Of(ArticleSite.Indicted(Name))).AddSingleton<ILoggerProvider>(log)
            .AddSingleton<IWebSearch>(FakeWebSearch.Finding("https://news.example.test/s/1")), ("Search:Provider", "gemini"), ("Search:Gemini:ApiKey", "test-key"), ("Search:Gemini:Model", "test-model"),
            ("Search:AllowedHosts:0", "news.example.test"), ("Logging:LogLevel:Default", "Trace"));
        using var client = host.CreateClient();
        await client.PostAsync("/api/v1/cases/no-such-case/searches", null, Ct).JsonAsync(HttpStatusCode.NotFound);
        var caseId = await client.PostAsJsonAsync("/api/v1/cases", new { subjectRef = "s-search", triggerEventId = "e-search", files = ListSearchFiles.Case(Name) }, Ct).CreatedIdAsync();

        using var posted = await client.PostAsync($"/api/v1/cases/{caseId}/searches", null, Ct);

        var queued = await Task.FromResult(posted).JsonAsync(HttpStatusCode.Accepted);
        var searchId = queued.At("searchId");
        Assert.Equal(("QUEUED", caseId, $"/api/v1/cases/{caseId}/searches/{searchId}"), (queued.At("status"), queued.At("caseId"), posted.Headers.Location!.ToString()));
        Assert.Equal(QueuedKeys, Keys(queued));
        var run = await client.FinishedRunAsync($"/api/v1/cases/{caseId}/searches/{searchId}");
        Assert.Equal("COMPLETED", run.At("status"));
        Assert.Equal([.. QueuedKeys, .. SearchedKeys], Keys(run));
        Assert.Equal(["text", "keywordList", "outcome"], Keys(run["queries"]![0]));
        Assert.Equal(["query", "rank", "url", "title", "outcome", "documentId", "documentStatus", "use"], Keys(run["results"]![0]));

        await client.GetAsync($"/api/v1/cases/other-case/searches/{searchId}", Ct).JsonAsync(HttpStatusCode.NotFound);
        await Wait.UntilAsync(() => Task.FromResult(log.Entries.Any(l => l.Contains($"Search {searchId}: Completed", StringComparison.Ordinal))), seen => seen, "the completed run to be logged", Ct);
        Assert.DoesNotContain(log.Entries, l => l.Contains(Name, StringComparison.Ordinal));
    }
}

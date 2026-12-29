using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json.Nodes;
using Aml.Core.Cases.State;
using Aml.Core.PartiesAndLists.Retrieval;
using Aml.Core.Search;
using Aml.Infra.Search.Gemini;
using Aml.Services.Cases.CaseJobs;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Aml.Tests.Integration.Cases;

[Integration(typeof(CaseSearchJob))]
public sealed class SearchPersonalDataBoundaryTests : IDisposable
{
    private const string Key = "test-key-boundary", Link = "https://vertexaisearch.cloud.google.com/grounding-api-redirect/1", Found = "https://news.example.test/boundary/2";

    private const string Answer = $$$"""
        {"candidates":[{"finishReason":"STOP","groundingMetadata":{"searchEntryPoint":{"renderedContent":"<div></div>"},
          "groundingChunks":[{"web":{"uri":"{{{Link}}}","title":"news.example.test"}},{"web":{"uri":"https://blog.example.org/x","title":"blog"}}]}}]}
        """;

    private static readonly CaseWorkflow SearchesOnly = new(LooksUpJudgments: false, SearchesWeb: true);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private readonly SentRequests _sent = new();
    private readonly EveryLog _log = new();

    private static readonly string[] JsonHeaders = ["Accept: application/json", "Content-Type: application/json; charset=utf-8"];

    public void Dispose() => _log.Dispose();

    private static WebStub Google() =>
        new(u => u.Host == "gemini.example.test" ? (HttpStatusCode.OK, "application/json", Encoding.UTF8.GetBytes(Answer)) : (HttpStatusCode.Found, "location:" + Found, []));

    private static GeminiWebSearch Gemini(HttpClient http) =>
        new(http, GeminiSettings.Read("gemini", Key, "test-model", "https://gemini.example.test/")!, WebStub.Dns(), TimeProvider.System);

    private static async Task<(string CaseId, string SearchId, JsonNode Run)> SearchedAsync(HttpClient client)
    {
        var files = MarkedCustomer.Files().Where(file => !file.Key.StartsWith("新聞資訊_", StringComparison.Ordinal)).ToDictionary();
        files[ListSearchFiles.FileName(MarkedCustomer.ProfileId)] = ListSearchFiles.Profile(MarkedCustomer.ProfileId, [MarkedCustomer.Name], [], dob: "1972/3/14");
        var caseId = await client.AnalysedIdAsync(client.PostAsJsonAsync("/api/v1/cases", new { subjectRef = MarkedCustomer.SubjectRef, triggerEventId = MarkedCustomer.TriggerId, files }, Ct));
        var searchId = (await client.FinishedCaseAsync(caseId)).At("webSearch/searchId")!;
        return (caseId, searchId, await client.GetNodeAsync($"/api/v1/cases/{caseId}/searches/{searchId}"));
    }

    private static List<string> SentQueries(JsonNode run) => [.. run["queries"]!.AsArray().Where(q => q.At("outcome") == "SENT").Select(q => q.At("text")!)];

    [Fact]
    public async Task A_search_sends_only_its_query_text_to_gemini_and_bare_link_requests_to_google()
    {
        await using var bank = new ApiHost();
        await using var host = AskingGemini(bank);
        using var client = host.CreateClient();

        var (caseId, searchId, run) = await SearchedAsync(client);

        Assert.Equal(("COMPLETED", Found), (run.At("status"), run.At("results/0/url")));
        await Wait.UntilAsync(() => Task.FromResult(_log.Entries.Any(l => l.Contains($"Search {searchId}: Completed", StringComparison.Ordinal))), seen => seen, "the completed run to be logged", Ct);
        var queries = SentQueries(run);
        var (calls, hops) = (_sent.All.Where(s => s.Method == "POST").ToList(), _sent.All.Where(s => s.Method != "POST").ToList());
        Assert.Equal(queries, calls.Select(c => c.Json.At("contents/0/parts/0/text")));
        Assert.Contains(queries, q => q.Contains(MarkedCustomer.Name, StringComparison.Ordinal));
        Assert.All(calls, AssertAsksGeminiAlone);
        Assert.All(hops, h => Assert.Equal(("GET " + Link, 0, ""), (h.Operation, h.Headers.Count, h.Body)));
        Assert.Equal(queries.Count, hops.Count);
        Assert.DoesNotContain(_log.Entries, l => l.Contains(Key, StringComparison.Ordinal));
        AssertNamed(caseId, marker => marker is MarkedCustomer.Name or MarkedCustomer.EnglishName ? calls : []);
    }

    private WebApplicationFactory<Program> AskingGemini(ApiHost bank) => bank.With(s =>
    {
        s.ConfigureHttpClientDefaults(c => c.AddHttpMessageHandler(_sent.Handler));
        s.AddHttpClient(GeminiWebSearch.HttpClientName).ConfigurePrimaryHttpMessageHandler(Google);
        s.AddSingleton<IWebSearch>(sp => Gemini(sp.GetRequiredService<IHttpClientFactory>().CreateClient(GeminiWebSearch.HttpClientName)));
        s.AddSite(ArticleSite.Of(ArticleSite.Indicted("林志強"))).AddSingleton<ILoggerProvider>(_log).AddSingleton(SearchesOnly);
    }, ("Search:Provider", "gemini"), ("Search:Gemini:ApiKey", Key), ("Search:Gemini:Model", "test-model"), ("Search:Gemini:BaseUrl", "https://gemini.example.test/"),
        ("Search:AllowedHosts:0", "news.example.test"), ("Logging:LogLevel:Default", "Trace"));

    private static void AssertAsksGeminiAlone(SentRequest c)
    {
        Assert.Equal("https://gemini.example.test/v1beta/models/test-model:generateContent", c.Url);
        Assert.Equal([$"x-goog-api-key: {Key}", .. JsonHeaders], c.Headers);
        Assert.Equal(["contents", "contents[]", "contents[].parts", "contents[].parts[]", "contents[].parts[].text", "tools", "tools[]", "tools[].google_search"], c.Paths.Order(StringComparer.Ordinal));
    }

    [Fact]
    public async Task A_search_through_the_platform_sends_only_each_query_and_its_count_and_pins_the_allowed_document()
    {
        var platformLog = new EveryLog();
        await using var platform = new PlatformHost(s => s.AddSingleton<IWebSearch>(Gemini(new HttpClient(Google())))
            .AddSite(ArticleSite.Of(ArticleSite.Indicted(MarkedCustomer.Name))).AddSingleton<ILoggerProvider>(platformLog), "Trace", "Development", ("Search:AllowedHosts:0", "news.example.test"));
        await using var bank = new ApiHost();
        await using var split = bank.OnPlatform(platform.Server.CreateHandler(), ("Logging:LogLevel:Default", "Trace"))
            .With(s => s.AddSingleton(SearchesOnly).AddSingleton<ILoggerProvider>(_log).ConfigureHttpClientDefaults(c => c.AddHttpMessageHandler(_sent.Handler)));
        using var client = split.CreateClient();

        var (caseId, _, run) = await SearchedAsync(client);

        Assert.Equal(("COMPLETED", "platform", "2"), (run.At("status"), run.At("provider"), run.At("revision")));
        Assert.Equal([(Found, "ALLOWED", "PINNED"), ("https://blog.example.org/x", "NOT_ALLOWED", null)], run["results"]!.AsArray().Take(2).Select(r => (r.At("url"), r.At("outcome"), r.At("use"))));
        Assert.Contains(Assert.Single((await split.AnalysisAsync(caseId, 2)).Result.Documents!).Persons, p => p is { Name: MarkedCustomer.Name, Mode: RetrievalMode.SourceSearch });

        var bySent = _sent.All.ToLookup(s => s.Operation["POST http://platform.test/v1/".Length..]);
        var queries = SentQueries(run);
        AssertOnlyEachQueryAndItsCount(bySent, queries);
        Assert.Equal(1, await platform.TransientDocumentsAsync());
        Assert.DoesNotContain(platformLog.Entries, l => queries.Concat(MarkedCustomer.Markers(caseId)).Any(m => l.Contains(m, StringComparison.OrdinalIgnoreCase)));
        Assert.NotEmpty(platformLog.Entries);
        AssertNamed(caseId, marker => MayName(marker, bySent));
    }

    private static IEnumerable<SentRequest> MayName(string marker, ILookup<string, SentRequest> bySent) => marker switch
    {
        MarkedCustomer.Name => bySent["searches"].Concat(bySent["readings"]),
        MarkedCustomer.EnglishName => bySent["searches"],
        _ => [],
    };

    private void AssertOnlyEachQueryAndItsCount(ILookup<string, SentRequest> bySent, List<string> queries)
    {
        Assert.Equal(["documents/lookup", "readings", "searches"], bySent.Select(g => g.Key).Order(StringComparer.Ordinal));
        Assert.All(_sent.All.SelectMany(s => s.Headers), h => Assert.Contains(h, JsonHeaders));
        Assert.Contains(queries, q => q.Contains(MarkedCustomer.Name, StringComparison.Ordinal));
        Assert.Equal(queries.Select(q => q + " 10"), bySent["searches"].Select(s => $"{s.Json.At("query")} {s.Json.At("count")}"));
        Assert.All(bySent["searches"], s => Assert.Equal(["count", "query"], s.Paths.Order(StringComparer.Ordinal)));
        Assert.All(bySent["documents/lookup"], s => Assert.Equal($$"""{"documentIds":["{{DocumentId.Of(Found)}}"],"waitSeconds":30,"includeText":true}""", s.Body));
    }

    private void AssertNamed(string caseId, Func<string, IEnumerable<SentRequest>> inTheBodyOf)
    {
        Assert.NotEmpty(_log.Entries);
        Assert.All(MarkedCustomer.Markers(caseId), marker =>
        {
            Assert.DoesNotContain(_sent.All, s => s.HeadNames(marker));
            Assert.DoesNotContain(_sent.All.Except(inTheBodyOf(marker)), s => s.BodyNames(marker));
            Assert.DoesNotContain(_log.Entries, l => l.Contains(marker, StringComparison.OrdinalIgnoreCase));
        });
    }
}

using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json.Nodes;
using Aml.Core.Search;
using Aml.Infra.PublicTextReading.Web.Fetch;
using Aml.Infra.Search.Persistence;
using Aml.Services.Cases.CaseJobs;
using Aml.Services.Ports;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;

namespace Aml.Tests.Architecture.Cases;

[Architecture(typeof(CaseSearchJob))]
public sealed class SearchesApiRetryTests(ApiHost api) : IClassFixture<ApiHost>
{
    private const string Name = "司徒標記";

    private sealed class FakeSearch : IWebSearch
    {
        public string Provider => "fake";

        public Task<WebSearchAnswer> SearchAsync(string query, int count, CancellationToken ct) =>
            Task.FromResult(new WebSearchAnswer([new(1, "https://news.example.test/s/1", "標題", "摘要")]));
    }

    private sealed class FailingCompletion(ISearchStore inner, Func<Task> hook) : ISearchStore
    {
        private Func<Task>? _hook = hook;

        public Task QueueAsync(SearchRun run, NewJob job, CancellationToken ct) => inner.QueueAsync(run, job, ct);
        public Task<SearchRun?> GetAsync(SearchId searchId, CancellationToken ct) => inner.GetAsync(searchId, ct);
        public Task<SearchRun?> LatestAsync(CaseId caseId, CancellationToken ct) => inner.LatestAsync(caseId, ct);
        public Task<bool> SaveAsync(SearchRun run, string leaseOwner, CancellationToken ct) =>
            run.Status == SearchRunStatus.Completed && Interlocked.Exchange(ref _hook, null) is { } once ? FailAfterAsync(once) : inner.SaveAsync(run, leaseOwner, ct);
        public Task<bool> SaveIntentAsync(SearchId searchId, SearchWriteIntent intent, string leaseOwner, CancellationToken ct) => inner.SaveIntentAsync(searchId, intent, leaseOwner, ct);
        public Task<SearchWriteIntent?> GetIntentAsync(SearchId searchId, CancellationToken ct) => inner.GetIntentAsync(searchId, ct);

        private static async Task<bool> FailAfterAsync(Func<Task> once)
        {
            await once();
            throw new IOException("disk");
        }
    }

    [Fact]
    public async Task A_reanalysis_on_request_between_a_search_s_attempts_leaves_its_retry_no_revision_to_write()
    {
        var ct = TestContext.Current.CancellationToken;
        var files = ListSearchFiles.Case(Name);
        HttpClient? client = null;
        string? caseId = null;
        var revisions = new List<int>();
        async Task ReanalyseOnRequest() => revisions.AddRange([await CurrentRevisionAsync(client!, caseId, ct), await ReanalysedRevisionAsync(client!, caseId, ct)]);
        await using var host = FailingOnce(ReanalyseOnRequest);
        client = host.CreateClient();
        using var created = await client.PostAsJsonAsync("/api/v1/cases", new { subjectRef = "s-search-limit", triggerEventId = "e-search-limit", files }, ct);
        caseId = (string)JsonNode.Parse(await created.Content.ReadAsStringAsync(ct))!["caseId"]!;

        using var posted = await client.PostAsync($"/api/v1/cases/{caseId}/searches", null, ct);
        var searchId = (string)JsonNode.Parse(await posted.Content.ReadAsStringAsync(ct))!["searchId"]!;
        var run = await Wait.UntilAsync(async () => JsonNode.Parse(await client.GetStringAsync($"/api/v1/cases/{caseId}/searches/{searchId}", ct))!,
            r => (string?)r["status"] is "COMPLETED" or "FAILED", "the search to complete", ct);

        revisions.Add(await CurrentRevisionAsync(client, caseId, ct));
        Assert.Equal(("COMPLETED", 2), ((string)run["status"]!, (int)run["revision"]!));
        Assert.Equal([2, 3, 3], revisions);
        client.Dispose();
    }

    private static async Task<int> CurrentRevisionAsync(HttpClient client, string? caseId, CancellationToken ct) =>
        (int)JsonNode.Parse(await client.GetStringAsync($"/api/v1/cases/{caseId}?view=summary", ct))!["currentRevision"]!;

    private static async Task<int> ReanalysedRevisionAsync(HttpClient client, string? caseId, CancellationToken ct)
    {
        using var form = new MultipartFormDataContent();
        foreach (var (file, text) in ListSearchFiles.Case(Name)) form.Add(new StringContent(text), "files", file);
        using var reanalysed = await client.PostAsync($"/api/v1/cases/{caseId}/analyses", form, ct);
        return (int)JsonNode.Parse(await reanalysed.Content.ReadAsStringAsync(ct))!["currentRevision"]!;
    }

    private WebApplicationFactory<Program> FailingOnce(Func<Task> hook)
    {
        var article = $"<html><body><article><p>〔本報記者／臺北報導〕被告{Name}涉嫌詐欺，遭臺北地檢署提起公訴。</p></article></body></html>";
        var stub = new WebStub(u => u.AbsolutePath == "/robots.txt" ? (HttpStatusCode.NotFound, "text/plain", []) : (HttpStatusCode.OK, "text/html", Encoding.UTF8.GetBytes(article)));
        return api.WithWebHostBuilder(b =>
        {
            b.UseSetting("Search:AllowedHosts:0", "news.example.test");
            b.UseSetting("Batch:RetryDelay", "00:00:00.010");
            b.ConfigureTestServices(s =>
            {
                s.AddSingleton(new PoliteFetcher("test-agent", TimeSpan.Zero, WebStub.Dns(), stub));
                s.AddSingleton<IWebSearch, FakeSearch>();
                s.AddSingleton<ISearchStore>(sp => new FailingCompletion(sp.GetRequiredService<SearchStore>(), hook));
            });
        });
    }
}

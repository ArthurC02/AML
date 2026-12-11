using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json.Nodes;
using Aml.Core.Search;
using Aml.Infra.PublicTextReading.Web;
using Aml.Infra.Search;
using Aml.Services.Ports;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Aml.Tests.E2E.Pages;

/// <summary>
/// The grounding search through the API (external-sources.md#grounding-search-source-3): a host with no provider and no
/// platform answers SEARCH_NOT_CONFIGURED; with a fake provider composed, POST queues the run, the job worker searches, reads the page
/// found and re-analyses the Case, and GET returns the run. Invented names; the web is served from memory.
/// </summary>
public sealed class SearchesApiTests(ApiHost api) : IClassFixture<ApiHost>
{
    private const string Name = "司徒標記";

    private sealed class FakeSearch : IWebSearch
    {
        public string Provider => "fake";

        public Task<WebSearchAnswer> SearchAsync(string query, int count, CancellationToken ct) =>
            Task.FromResult(new WebSearchAnswer([new(1, "https://news.example.test/s/1", "標題", "摘要")]));
    }

    private sealed class Lines : ILoggerProvider, ILogger
    {
        public ConcurrentQueue<string> Written { get; } = new();
        public ILogger CreateLogger(string categoryName) => this;
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => true;
        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) =>
            Written.Enqueue($"{formatter(state, exception)} {exception}");
        public void Dispose() { }
    }

    // No provider (Search:Provider unset) and no platform: the host answers 501 and queues nothing. With Platform:Url the
    // platform searches (PlatformSearchApiTests).
    [Fact]
    public async Task A_search_on_a_host_without_a_provider_is_SEARCH_NOT_CONFIGURED()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var host = api.WithWebHostBuilder(_ => { });
        using var client = host.CreateClient();

        using var response = await client.PostAsync("/api/cases/any-case/searches", null, ct);

        Assert.Equal(HttpStatusCode.NotImplemented, response.StatusCode);
        Assert.Equal("/api/codes/SEARCH_NOT_CONFIGURED", (string?)JsonNode.Parse(await response.Content.ReadAsStringAsync(ct))!["type"]);
    }

    // getSearch's description names every code a run can carry, so it cannot go stale behind the enums; neither operation
    // names a code the enums do not hold.
    [Fact]
    public async Task The_search_operations_describe_every_code_a_run_carries()
    {
        var ct = TestContext.Current.CancellationToken;
        // A host of its own, stopped at the end: the fixture's hosts share one database, and a host left running without a
        // provider would take another test's SEARCH_WEB job and dead-letter it.
        await using var host = api.WithWebHostBuilder(_ => { });
        using var client = host.CreateClient();
        var paths = JsonNode.Parse(await client.GetStringAsync("/openapi/v1.json", ct))!["paths"]!;
        var get = (string)paths["/api/cases/{caseId}/searches/{searchId}"]!["get"]!["description"]!;
        var post = (string)paths["/api/cases/{caseId}/searches"]!["post"]!["description"]!;

        var codes = Enum.GetValues<SearchQueryOutcome>().Select(Aml.Core.SharedKernel.EnumCodes.Code)
            .Concat(Enum.GetValues<SearchResultOutcome>().Select(Aml.Core.SharedKernel.EnumCodes.Code))
            .Concat(Enum.GetValues<PageOutcome>().Select(Aml.Core.SharedKernel.EnumCodes.Code))
            .Concat(Enum.GetValues<SearchRunStatus>().Select(Aml.Core.SharedKernel.EnumCodes.Code));
        Assert.All(codes, code => Assert.Contains(code, get, StringComparison.Ordinal));
        Assert.All(new[] { get, post }, d => Assert.DoesNotContain("DIGIT_RUN", d, StringComparison.Ordinal));
        Assert.Contains("Search:MaxWaitMinutes", post, StringComparison.Ordinal);
    }

    // What HTTP adds to the flow the Integration tests hold (SearchTests): the 202 body and its Location, the GET body's shape,
    // the 404s, and the production log line naming the run by its id, never by the name searched.
    [Fact]
    public async Task A_search_is_queued_and_read_back_over_http_and_logged_without_the_name()
    {
        var ct = TestContext.Current.CancellationToken;
        var article = $"<html><body><article><p>〔本報記者／臺北報導〕被告{Name}涉嫌詐欺，遭臺北地檢署提起公訴。</p></article></body></html>";
        var stub = new WebStub(u => u.AbsolutePath == "/robots.txt" ? (HttpStatusCode.NotFound, "text/plain", []) : (HttpStatusCode.OK, "text/html", Encoding.UTF8.GetBytes(article)));
        var log = new Lines();
        await using var host = api.WithWebHostBuilder(b =>
        {
            b.UseSetting("Search:AllowedHosts:0", "news.example.test");
            b.UseSetting("Logging:LogLevel:Default", "Trace");
            b.ConfigureTestServices(s =>
            {
                s.AddSingleton(new PoliteFetcher("test-agent", TimeSpan.Zero, WebStub.Dns(), stub));
                s.AddSingleton<IWebSearch, FakeSearch>();
                s.AddSingleton<ILoggerProvider>(log);
            });
        });
        using var client = host.CreateClient();
        Assert.Equal(HttpStatusCode.NotFound, (await client.PostAsync("/api/cases/no-such-case/searches", null, ct)).StatusCode);
        using var created = await client.PostAsJsonAsync("/api/cases", new { subjectRef = "s-search", triggerEventId = "e-search", files = ListSearchFiles.Case(Name) }, ct);
        var caseId = (string)JsonNode.Parse(await created.Content.ReadAsStringAsync(ct))!["caseId"]!;

        using var posted = await client.PostAsync($"/api/cases/{caseId}/searches", null, ct);

        Assert.Equal(HttpStatusCode.Accepted, posted.StatusCode);
        var queued = JsonNode.Parse(await posted.Content.ReadAsStringAsync(ct))!;
        var searchId = (string)queued["searchId"]!;
        Assert.Equal(("QUEUED", caseId, $"/api/cases/{caseId}/searches/{searchId}"), ((string)queued["status"]!, (string)queued["caseId"]!, posted.Headers.Location!.ToString()));
        string[] runKeys = ["searchId", "caseId", "status", "problem", "jobId", "batchId", "requestedAt", "provider", "searchedAt", "completedAt", "revision", "queries", "results"];
        Assert.Equal(runKeys, queued.AsObject().Select(p => p.Key));
        var run = await Wait.UntilAsync(async () => JsonNode.Parse(await client.GetStringAsync($"/api/cases/{caseId}/searches/{searchId}", ct))!,
            r => (string?)r["status"] is "COMPLETED" or "FAILED", "the search to complete", ct);
        Assert.Equal(("COMPLETED", (string?)null), ((string)run["status"]!, (string?)run["problem"]));
        Assert.Equal(runKeys, run.AsObject().Select(p => p.Key));
        Assert.Equal(["text", "keywordList", "outcome", "searchSuggestions"], run["queries"]![0]!.AsObject().Select(p => p.Key));
        Assert.Equal(["query", "rank", "url", "title", "outcome", "rule", "pageId", "pageStatus", "judgmentStatus", "tier", "use"],
            run["results"]![0]!.AsObject().Select(p => p.Key));

        // A run is read only under its own Case; the log names the run by its id, never by the name searched.
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync($"/api/cases/other-case/searches/{searchId}", ct)).StatusCode);
        // The run is stored before its change is logged (SearchService.CompleteAsync), so COMPLETED can be read first.
        await Wait.UntilAsync(() => Task.FromResult(log.Written.Any(l => l.StartsWith($"Search {searchId}: Completed", StringComparison.Ordinal))),
            seen => seen, "the completed run to be logged", ct);
        Assert.DoesNotContain(log.Written, l => l.Contains(Name, StringComparison.Ordinal));
    }

    /// <summary>The search store, which runs <paramref name="hook"/> before the first save of a run COMPLETED, then fails it as a full disk does.</summary>
    private sealed class FailingCompletion(ISearchStore inner, Func<Task> hook) : ISearchStore
    {
        private Func<Task>? _hook = hook;

        public Task QueueAsync(SearchRun run, NewJob job, CancellationToken ct) => inner.QueueAsync(run, job, ct);
        public Task<SearchRun?> GetAsync(string searchId, CancellationToken ct) => inner.GetAsync(searchId, ct);
        public Task SaveAsync(SearchRun run, CancellationToken ct) =>
            run.Status == SearchRunStatus.Completed && Interlocked.Exchange(ref _hook, null) is { } once ? FailAfterAsync(once) : inner.SaveAsync(run, ct);
        public Task SaveIntentAsync(string searchId, SearchWriteIntent intent, CancellationToken ct) => inner.SaveIntentAsync(searchId, intent, ct);
        public Task<SearchWriteIntent?> GetIntentAsync(string searchId, CancellationToken ct) => inner.GetIntentAsync(searchId, ct);

        private static async Task FailAfterAsync(Func<Task> once)
        {
            await once();
            throw new IOException("disk");
        }
    }

    // One revision a SEARCH_WEB job (pipeline-api-and-batch.md#controls, checkpoint): the run writes revision 2 and fails
    // before its save; a re-analysis on request replaces the input without the found file (revision 3); the retry finds its
    // file in revision 2 and writes nothing, so the run records 2 and the Case stays at 3.
    [Fact]
    public async Task A_reanalysis_on_request_between_a_search_s_attempts_leaves_its_retry_no_revision_to_write()
    {
        var ct = TestContext.Current.CancellationToken;
        var article = $"<html><body><article><p>〔本報記者／臺北報導〕被告{Name}涉嫌詐欺，遭臺北地檢署提起公訴。</p></article></body></html>";
        var stub = new WebStub(u => u.AbsolutePath == "/robots.txt" ? (HttpStatusCode.NotFound, "text/plain", []) : (HttpStatusCode.OK, "text/html", Encoding.UTF8.GetBytes(article)));
        var files = ListSearchFiles.Case(Name);
        HttpClient? client = null;
        string? caseId = null;
        var revisions = new List<int>();
        async Task ReanalyseOnRequest()
        {
            revisions.Add((int)JsonNode.Parse(await client!.GetStringAsync($"/api/cases/{caseId}?view=summary", ct))!["currentRevision"]!);
            using var form = new MultipartFormDataContent();
            foreach (var (file, text) in files) form.Add(new StringContent(text), "files", file);
            using var reanalysed = await client.PostAsync($"/api/cases/{caseId}/analyses", form, ct);
            revisions.Add((int)JsonNode.Parse(await reanalysed.Content.ReadAsStringAsync(ct))!["currentRevision"]!);
        }
        await using var host = api.WithWebHostBuilder(b =>
        {
            b.UseSetting("Search:AllowedHosts:0", "news.example.test");
            b.UseSetting("Batch:RetryDelay", "00:00:00.010");
            b.ConfigureTestServices(s =>
            {
                s.AddSingleton(new PoliteFetcher("test-agent", TimeSpan.Zero, WebStub.Dns(), stub));
                s.AddSingleton<IWebSearch, FakeSearch>();
                s.AddSingleton<ISearchStore>(sp => new FailingCompletion(sp.GetRequiredService<SearchStore>(), ReanalyseOnRequest));
            });
        });
        client = host.CreateClient();
        using var created = await client.PostAsJsonAsync("/api/cases", new { subjectRef = "s-search-limit", triggerEventId = "e-search-limit", files }, ct);
        caseId = (string)JsonNode.Parse(await created.Content.ReadAsStringAsync(ct))!["caseId"]!;

        using var posted = await client.PostAsync($"/api/cases/{caseId}/searches", null, ct);
        var searchId = (string)JsonNode.Parse(await posted.Content.ReadAsStringAsync(ct))!["searchId"]!;
        var run = await Wait.UntilAsync(async () => JsonNode.Parse(await client.GetStringAsync($"/api/cases/{caseId}/searches/{searchId}", ct))!,
            r => (string?)r["status"] is "COMPLETED" or "FAILED", "the search to complete", ct);

        revisions.Add((int)JsonNode.Parse(await client.GetStringAsync($"/api/cases/{caseId}?view=summary", ct))!["currentRevision"]!);
        Assert.Equal(("COMPLETED", 2), ((string)run["status"]!, (int)run["revision"]!));
        Assert.Equal([2, 3, 3], revisions);
        client.Dispose();
    }
}

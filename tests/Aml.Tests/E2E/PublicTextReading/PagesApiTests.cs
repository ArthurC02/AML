using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json.Nodes;
using Aml.Infra.PublicTextReading.Web;
using Aml.Infra.PublicTextReading.Web.Fetch;
using Aml.Services.Ports;
using Aml.Services.PublicTextReading.Pages;
using Aml.Tests.Synthetic;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;

namespace Aml.Tests.E2E.PublicTextReading;

/// <summary>
/// Received URLs through the API (external-sources.md#received-url-source-2): POST /api/v1/pages queues the fetches, the job
/// worker reads the page, GET /api/v1/pages/{pageId} returns its persons. The web is served from memory: the host's fetcher is
/// replaced by one over a stub handler and a host table.
/// </summary>
[EndToEnd(typeof(PageReceiver))]
public sealed class PagesApiTests(ApiHost api) : IClassFixture<ApiHost>
{
    private const string Page = "<html><body><article><h1>詐欺案起訴</h1><p>被告王大明（男，45歲）涉嫌詐欺，遭臺北地檢署提起公訴。</p><p>證人李小華到庭。</p></article></body></html>";

    [Fact]
    public async Task A_received_url_is_fetched_by_a_job_and_its_persons_are_returned_once_read()
    {
        var ct = TestContext.Current.CancellationToken;
        var stub = new WebStub(u => u.AbsolutePath == "/robots.txt" ? (HttpStatusCode.NotFound, "text/plain", []) : (HttpStatusCode.OK, "text/html", Encoding.UTF8.GetBytes(Page)));
        await using var host = Offline(stub);
        using var client = host.CreateClient();

        var posted = await client.PostAsJsonAsync("/api/v1/pages", Urls("https://News.Example.test/case/7?utm_source=feed#top"), ct);
        Assert.Equal(HttpStatusCode.OK, posted.StatusCode);
        // The receipt, nothing of the page beyond it: its id, URL, status and request time; problem and fetchedAt null.
        var queued = JsonNode.Parse(await posted.Content.ReadAsStringAsync(ct))!["pages"]![0]!;
        var pageId = (string)queued["receipt"]!["pageId"]!;
        Assert.Equal(["pageId", "url", "status", "requestedAt", "problem", "fetchedAt"], queued["receipt"]!.AsObject().Select(p => p.Key));
        Assert.Equal(("https://news.example.test/case/7", "PENDING", (JsonNode?)null), ((string)queued["receipt"]!["url"]!, (string)queued["receipt"]!["status"]!, queued["rule"]));

        var full = await Wait.UntilAsync(async () => JsonNode.Parse(await client.GetStringAsync($"/api/v1/pages/{pageId}?view=full", ct))!,
            p => (string?)p["status"] != "PENDING", "the page to be read", ct);
        Assert.Equal(("READ", "詐欺案起訴"), ((string)full["status"]!, (string)full["title"]!));
        var wang = full["persons"]![0]!;
        Assert.Equal(($"WEB:{pageId}-1", "王大明", "INDICTED", 45, "MALE"),
            ((string)wang["profileKey"]!, (string)wang["name"]!, (string)wang["stage"]!, (int)wang["statedAge"]!, (string)wang["statedGender"]!));
        Assert.Equal(["王大明", "李小華"], full["persons"]!.AsArray().Select(p => (string)p!["name"]!));
        Assert.Equal(["/robots.txt", "/case/7"], stub.Requested);

        // The summary (default) leaves out the text and what is stated next to a name; a second POST the same day gets it as stored.
        var summary = JsonNode.Parse(await client.GetStringAsync($"/api/v1/pages/{pageId}", ct))!;
        Assert.Null(summary["text"]);
        Assert.Equal((0, (JsonNode?)null), (summary["persons"]![0]!["identifiers"]!.AsArray().Count, summary["persons"]![0]!["statedAge"]));
        var again = await client.PostAsJsonAsync("/api/v1/pages", Urls("https://news.example.test/case/7"), ct);
        Assert.Equal((HttpStatusCode.OK, "READ"), (again.StatusCode, (string?)JsonNode.Parse(await again.Content.ReadAsStringAsync(ct))!["pages"]![0]!["receipt"]!["status"]));
        Assert.Equal(2, stub.Requested.Count);

        // The page id is the whole SHA-256 of the canonical URL (printf '%s' https://news.example.test/case/7 | sha256sum);
        // its first 16 digits name no page.
        Assert.Equal("0a19321d829332193f4b2fdf8349753a4411e557bea94406edafde4397f92cbf", pageId);
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync($"/api/v1/pages/{pageId[..16]}", ct)).StatusCode);
    }

    // A FETCH_PAGE job that dies leaves its page FAILED with the job's code; the page names that job and its batch, and the
    // batch's rerun reads the page under the same job (external-sources.md#received-url-source-2).
    [Fact]
    public async Task A_dead_page_job_is_named_on_the_page_and_a_rerun_of_its_batch_reads_the_page()
    {
        var ct = TestContext.Current.CancellationToken;
        var stub = new WebStub(u => u.AbsolutePath == "/robots.txt" ? (HttpStatusCode.NotFound, "text/plain", []) : (HttpStatusCode.OK, "text/html", Encoding.UTF8.GetBytes(Page)));
        var breaks = 1;
        await using var host = api.WithWebHostBuilder(b =>
        {
            b.UseSetting("Batch:MaxAttempts", "1");
            b.ConfigureTestServices(s =>
            {
                var fetcher = new PoliteFetcher("test-agent", TimeSpan.Zero, WebStub.Dns(), stub);
                s.AddSingleton<IPublicPages>(new FakePublicPages((url, token) =>
                    Interlocked.Exchange(ref breaks, 0) == 1 ? throw new InvalidOperationException("reader broke") : WebPages.ReadAsync(fetcher, url, token)));
            });
        });
        using var client = host.CreateClient();
        var posted = await client.PostAsJsonAsync("/api/v1/pages", Urls("https://news.example.test/case/11"), ct);
        var pageId = (string)JsonNode.Parse(await posted.Content.ReadAsStringAsync(ct))!["pages"]![0]!["receipt"]!["pageId"]!;

        var failed = await Wait.UntilAsync(async () => JsonNode.Parse(await client.GetStringAsync($"/api/v1/pages/{pageId}", ct))!,
            p => (string?)p["status"] != "PENDING", "the page job to die", ct);
        Assert.Equal(("FAILED", "EXCEPTION:InvalidOperationException"), ((string)failed["status"]!, (string)failed["problem"]!));
        var (jobId, batchId) = ((string)failed["jobId"]!, (string)failed["batchId"]!);
        var item = JsonNode.Parse(await client.GetStringAsync($"/api/v1/batches/{batchId}?view=full", ct))!["items"]![0]!;
        Assert.Equal((jobId, "DEAD_LETTER"), ((string)item["jobId"]!, (string)item["status"]!));

        Assert.Equal(HttpStatusCode.OK, (await client.PostAsync($"/api/v1/batches/{batchId}/rerun", null, ct)).StatusCode);

        var read = await Wait.UntilAsync(async () => JsonNode.Parse(await client.GetStringAsync($"/api/v1/pages/{pageId}", ct))!,
            p => (string?)p["status"] == "READ", "the rerun to read the page", ct);
        Assert.Equal((jobId, batchId), ((string)read["jobId"]!, (string)read["batchId"]!));
    }

    // A URL that cannot be fetched is its own entry naming the rule; a request without URLs or with more than 500 is refused
    // whole; an unknown page is not found.
    [Theory]
    [InlineData("""{"urls":["https://user:secret@news.example.test/a"]}""", HttpStatusCode.OK, """{"pages":[{"receipt":null,"rule":"a user name or password in the URL"}]}""")]
    [InlineData("""{"urls":[]}""", HttpStatusCode.BadRequest, "MISSING")]
    [InlineData("""{}""", HttpStatusCode.BadRequest, "MISSING")]
    [InlineData("501", HttpStatusCode.BadRequest, "COUNT")]
    public async Task A_url_that_cannot_be_fetched_is_an_entry_naming_the_rule_and_a_request_without_urls_or_over_the_cap_is_refused(string body, HttpStatusCode status, string expected)
    {
        var ct = TestContext.Current.CancellationToken;
        var stub = new WebStub(_ => (HttpStatusCode.OK, "text/html", Encoding.UTF8.GetBytes(Page)));
        await using var host = Offline(stub);
        using var client = host.CreateClient();
        if (body == "501") body = System.Text.Json.JsonSerializer.Serialize(new { urls = Enumerable.Range(1, 501).Select(i => $"https://news.example.test/{i}") });

        var response = await client.PostAsync("/api/v1/pages", new StringContent(body, Encoding.UTF8, "application/json"), ct);

        var answer = JsonNode.Parse(await response.Content.ReadAsStringAsync(ct))!;
        Assert.Equal(status, response.StatusCode);
        if (status == HttpStatusCode.OK) Assert.True(JsonNode.DeepEquals(JsonNode.Parse(expected), answer), answer.ToJsonString());
        else Assert.Equal(("/api/v1/codes/INVALID_REQUEST", "urls", expected), ((string)answer["type"]!, (string)answer["errors"]![0]!["parameter"]!, (string)answer["errors"]![0]!["problem"]!));
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync($"/api/v1/pages/{new string('0', 64)}", ct)).StatusCode);
        Assert.Empty(stub.Requested);
    }

    [Fact]
    public async Task A_case_naming_a_page_waits_for_it_to_be_read_then_has_the_customer_on_it_as_a_hit()
    {
        var ct = TestContext.Current.CancellationToken;
        var customer = SyntheticCaseGenerator.Generate()[0];
        var name = customer.Subject.Names[0];
        var article = $"<html><body><article><p>〔本報記者／臺北報導〕被告{name}涉嫌詐欺，遭臺北地檢署提起公訴。</p><p>證人張文華到庭。</p></article></body></html>";
        using var gate = new ManualResetEventSlim();
        var stub = new WebStub(u =>
        {
            if (u.AbsolutePath == "/robots.txt") return (HttpStatusCode.NotFound, "text/plain", []);
            gate.Wait(TimeSpan.FromSeconds(30)); // the page stays PENDING until the test lets the fetch answer
            return (HttpStatusCode.OK, "text/html", Encoding.UTF8.GetBytes(article));
        });
        await using var host = Offline(stub);
        using var client = host.CreateClient();
        var pageId = (string)JsonNode.Parse(await (await client.PostAsJsonAsync("/api/v1/pages", Urls("https://news.example.test/case/9"), ct)).Content.ReadAsStringAsync(ct))!["pages"]![0]!["receipt"]!["pageId"]!;
        object Item(string trigger, params string[] pageIds) => new { subjectRef = "s-page", triggerEventId = trigger, files = customer.Files, pageIds };

        var early = await client.PostAsJsonAsync("/api/v1/cases", Item("e-1", pageId), ct);
        Assert.Equal(HttpStatusCode.Conflict, early.StatusCode);
        var notReady = JsonNode.Parse(await early.Content.ReadAsStringAsync(ct))!;
        Assert.Equal(("/api/v1/codes/PAGE_NOT_READY", pageId, "PENDING"), ((string)notReady["type"]!, (string)notReady["errors"]![0]!["pageId"]!, (string)notReady["errors"]![0]!["status"]!));
        // A multipart request naming the page and sending no files: the pages are checked before the files.
        using var noFiles = new MultipartFormDataContent { { new StringContent("s-page"), "subjectRef" }, { new StringContent("e-no-files"), "triggerEventId" }, { new StringContent(pageId), "pageIds" } };
        using var withoutFiles = await client.PostAsync("/api/v1/cases", noFiles, ct);
        Assert.Equal((HttpStatusCode.Conflict, "/api/v1/codes/PAGE_NOT_READY"),
            (withoutFiles.StatusCode, (string?)JsonNode.Parse(await withoutFiles.Content.ReadAsStringAsync(ct))!["type"]));

        gate.Set();
        await Wait.UntilAsync(async () => JsonNode.Parse(await client.GetStringAsync($"/api/v1/pages/{pageId}", ct))!, p => (string?)p["status"] == "READ", "the page to be read", ct);
        var created = await client.PostAsJsonAsync("/api/v1/cases", Item("e-1", pageId), ct);
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var detail = JsonNode.Parse(await client.GetStringAsync(created.Headers.Location!.ToString(), ct))!["effective"]!;
        var hit = detail["result"]!["hits"]!.AsArray().Single(h => ((string)h!["profile"]!["profileKey"]!).StartsWith("WEB:", StringComparison.Ordinal))!;
        Assert.Equal(($"WEB:{pageId}-1", "ADVERSE_MEDIA", "PAGE_READING", "INDICTED", "REVIEW"), ((string)hit["profile"]!["profileKey"]!, (string)hit["conditions"]![0]!["type"]!,
            (string)hit["conditions"]![0]!["basis"]!, (string)hit["conditions"]![0]!["legalStage"]!, (string)hit["pairResult"]!));
        Assert.Equal([("SOURCE_PAGE", true, name), ("SOURCE_PAGE", false, "張文華")],
            detail["result"]!["pages"]![0]!["persons"]!.AsArray().Select(p => ((string)p!["mode"]!, (bool)p["candidate"]!, (string)p["name"]!)));
        Assert.Equal(pageId, (string)detail["lineage"]!["pages"]![0]!["pageId"]!);

        // A re-analysis upload names the page again as a repeated form field.
        using var form = new MultipartFormDataContent();
        foreach (var (file, text) in customer.Files) form.Add(new StringContent(text), "files", file);
        form.Add(new StringContent(pageId), "pageIds");
        var caseId = (string)JsonNode.Parse(await created.Content.ReadAsStringAsync(ct))!["caseId"]!;
        var reanalysed = await client.PostAsync($"/api/v1/cases/{caseId}/analyses", form, ct);
        Assert.Equal((HttpStatusCode.OK, 2), (reanalysed.StatusCode, (int)JsonNode.Parse(await reanalysed.Content.ReadAsStringAsync(ct))!["currentRevision"]!));
        Assert.Equal(pageId, (string)JsonNode.Parse(await client.GetStringAsync($"/api/v1/cases/{caseId}/revisions/2", ct))!["lineage"]!["pages"]![0]!["pageId"]!);

        // A batch item names the page the same way; its job carries the page as submitted.
        var batchId = (string)JsonNode.Parse(await (await client.PostAsJsonAsync("/api/v1/batches", new[] { Item("e-3", pageId) }, ct)).Content.ReadAsStringAsync(ct))!["batchId"]!;
        var job = await Wait.UntilAsync(async () => JsonNode.Parse(await client.GetStringAsync($"/api/v1/batches/{batchId}?view=full", ct))!["items"]![0]!,
            i => (string?)i["status"] == "SUCCEEDED", "the batch item to succeed", ct);
        var batched = JsonNode.Parse(await client.GetStringAsync($"/api/v1/cases/{(string)job["caseId"]!}", ct))!["effective"]!["result"]!["hits"]!.AsArray();
        Assert.Contains(batched, h => (string?)h!["profile"]!["profileKey"] == $"WEB:{pageId}-1");

        // An unknown page id, and the page's own id in the earlier 16-digit form, are pages not found.
        foreach (var unknownId in new[] { new string('0', 64), pageId[..16] })
        {
            var unknown = await client.PostAsJsonAsync("/api/v1/cases", Item("e-2", unknownId), ct);
            Assert.Equal(HttpStatusCode.BadRequest, unknown.StatusCode);
            var unusable = JsonNode.Parse(await unknown.Content.ReadAsStringAsync(ct))!;
            Assert.Equal(("/api/v1/codes/PAGE_UNUSABLE", unknownId, "NOT_FOUND"),
                ((string)unusable["type"]!, (string)unusable["errors"]![0]!["pageId"]!, (string)unusable["errors"]![0]!["status"]!));
        }
    }

    private static object Urls(params string[] urls) => new { urls };

    // Every host of this class fetches from the stub: the shared host's own worker, with the system DNS, is never started.
    private Microsoft.AspNetCore.Mvc.Testing.WebApplicationFactory<Program> Offline(WebStub stub) =>
        api.WithWebHostBuilder(b => b.ConfigureTestServices(s => s.AddSingleton(new PoliteFetcher("test-agent", TimeSpan.Zero, WebStub.Dns(), stub))));
}

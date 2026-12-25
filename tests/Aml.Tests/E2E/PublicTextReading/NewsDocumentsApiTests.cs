using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json.Nodes;
using Aml.Infra.PublicTextReading.Web;
using Aml.Infra.PublicTextReading.Web.Fetch;
using Aml.Services.Ports;
using Aml.Services.PublicTextReading.Documents;
using Aml.Tests.Synthetic;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;

namespace Aml.Tests.E2E.PublicTextReading;

[EndToEnd(typeof(DocumentReceiver))]
public sealed class NewsDocumentsApiTests(ApiHost api) : IClassFixture<ApiHost>
{
    private const string Document = "<html><body><article><h1>詐欺案起訴</h1><p>被告王大明（男，45歲）涉嫌詐欺，遭臺北地檢署提起公訴。</p><p>證人李小華到庭。</p></article></body></html>";

    [Fact]
    public async Task A_received_url_is_fetched_by_a_job_and_its_persons_are_returned_once_read()
    {
        var ct = TestContext.Current.CancellationToken;
        var stub = new WebStub(u => u.AbsolutePath == "/robots.txt" ? (HttpStatusCode.NotFound, "text/plain", []) : (HttpStatusCode.OK, "text/html", Encoding.UTF8.GetBytes(Document)));
        await using var host = Offline(stub);
        using var client = host.CreateClient();

        var posted = await client.PostAsJsonAsync("/api/v1/documents", Urls("https://News.Example.test/case/7?utm_source=feed#top"), ct);
        Assert.Equal(HttpStatusCode.OK, posted.StatusCode);
        var queued = JsonNode.Parse(await posted.Content.ReadAsStringAsync(ct))!["documents"]![0]!;
        var documentId = (string)queued["receipt"]!["documentId"]!;
        Assert.Equal(["documentId", "url", "status", "requestedAt", "problem", "fetchedAt"], queued["receipt"]!.AsObject().Select(p => p.Key));
        Assert.Equal(("https://news.example.test/case/7", "PENDING", (JsonNode?)null), ((string)queued["receipt"]!["url"]!, (string)queued["receipt"]!["status"]!, queued["rule"]));

        var full = await Wait.UntilAsync(async () => JsonNode.Parse(await client.GetStringAsync($"/api/v1/documents/{documentId}?view=full", ct))!,
            p => (string?)p["status"] != "PENDING", "the page to be read", ct);
        Assert.Equal(("READ", "詐欺案起訴"), ((string)full["status"]!, (string)full["title"]!));
        var wang = full["persons"]![0]!;
        Assert.Equal(($"WEB:{documentId}-1", "王大明", "INDICTED", 45, "MALE"),
            ((string)wang["profileKey"]!, (string)wang["name"]!, (string)wang["stage"]!, (int)wang["statedAge"]!, (string)wang["statedGender"]!));
        Assert.Equal(["王大明", "李小華"], full["persons"]!.AsArray().Select(p => (string)p!["name"]!));
        Assert.Equal(["/robots.txt", "/case/7"], stub.Requested);

        var summary = JsonNode.Parse(await client.GetStringAsync($"/api/v1/documents/{documentId}", ct))!;
        Assert.Null(summary["text"]);
        Assert.Equal((0, (JsonNode?)null), (summary["persons"]![0]!["identifiers"]!.AsArray().Count, summary["persons"]![0]!["statedAge"]));
        var again = await client.PostAsJsonAsync("/api/v1/documents", Urls("https://news.example.test/case/7"), ct);
        Assert.Equal((HttpStatusCode.OK, "READ"), (again.StatusCode, (string?)JsonNode.Parse(await again.Content.ReadAsStringAsync(ct))!["documents"]![0]!["receipt"]!["status"]));
        Assert.Equal(2, stub.Requested.Count);

        Assert.Equal("0a19321d829332193f4b2fdf8349753a4411e557bea94406edafde4397f92cbf", documentId);
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync($"/api/v1/documents/{documentId[..16]}", ct)).StatusCode);
    }

    [Fact]
    public async Task A_dead_document_job_is_named_on_the_document_and_a_rerun_of_its_batch_reads_the_document()
    {
        var ct = TestContext.Current.CancellationToken;
        var stub = new WebStub(u => u.AbsolutePath == "/robots.txt" ? (HttpStatusCode.NotFound, "text/plain", []) : (HttpStatusCode.OK, "text/html", Encoding.UTF8.GetBytes(Document)));
        var breaks = 1;
        await using var host = api.WithWebHostBuilder(b =>
        {
            b.UseSetting("Batch:MaxAttempts", "1");
            b.ConfigureTestServices(s =>
            {
                var fetcher = new PoliteFetcher("test-agent", TimeSpan.Zero, WebStub.Dns(), stub);
                s.AddSingleton<IWebPages>(new FakeWebPages((url, token) =>
                    Interlocked.Exchange(ref breaks, 0) == 1 ? throw new InvalidOperationException("reader broke") : WebPages.ReadAsync(fetcher, url, token)));
            });
        });
        using var client = host.CreateClient();
        var posted = await client.PostAsJsonAsync("/api/v1/documents", Urls("https://news.example.test/case/11"), ct);
        var documentId = (string)JsonNode.Parse(await posted.Content.ReadAsStringAsync(ct))!["documents"]![0]!["receipt"]!["documentId"]!;

        var failed = await Wait.UntilAsync(async () => JsonNode.Parse(await client.GetStringAsync($"/api/v1/documents/{documentId}", ct))!,
            p => (string?)p["status"] != "PENDING", "the page job to die", ct);
        Assert.Equal(("FAILED", "EXCEPTION:InvalidOperationException"), ((string)failed["status"]!, (string)failed["problem"]!));
        var (jobId, batchId) = ((string)failed["jobId"]!, (string)failed["batchId"]!);
        var item = JsonNode.Parse(await client.GetStringAsync($"/api/v1/batches/{batchId}?view=full", ct))!["items"]![0]!;
        Assert.Equal((jobId, "DEAD_LETTER"), ((string)item["jobId"]!, (string)item["status"]!));

        Assert.Equal(HttpStatusCode.OK, (await client.PostAsync($"/api/v1/batches/{batchId}/rerun", null, ct)).StatusCode);

        var read = await Wait.UntilAsync(async () => JsonNode.Parse(await client.GetStringAsync($"/api/v1/documents/{documentId}", ct))!,
            p => (string?)p["status"] == "READ", "the rerun to read the page", ct);
        Assert.Equal((jobId, batchId), ((string)read["jobId"]!, (string)read["batchId"]!));
    }

    [Theory]
    [InlineData("""{"urls":["https://user:secret@news.example.test/a"]}""", HttpStatusCode.OK, """{"documents":[{"receipt":null,"rule":"a user name or password in the URL"}]}""")]
    [InlineData("""{"urls":[]}""", HttpStatusCode.BadRequest, "MISSING")]
    [InlineData("501", HttpStatusCode.BadRequest, "COUNT")]
    public async Task A_url_that_cannot_be_fetched_is_an_entry_naming_the_rule_and_a_request_without_urls_or_over_the_cap_is_refused(string body, HttpStatusCode status, string expected)
    {
        var ct = TestContext.Current.CancellationToken;
        var stub = new WebStub(_ => (HttpStatusCode.OK, "text/html", Encoding.UTF8.GetBytes(Document)));
        await using var host = Offline(stub);
        using var client = host.CreateClient();
        if (body == "501") body = System.Text.Json.JsonSerializer.Serialize(new { urls = Enumerable.Range(1, 501).Select(i => $"https://news.example.test/{i}") });

        var response = await client.PostAsync("/api/v1/documents", new StringContent(body, Encoding.UTF8, "application/json"), ct);

        var answer = JsonNode.Parse(await response.Content.ReadAsStringAsync(ct))!;
        Assert.Equal(status, response.StatusCode);
        if (status == HttpStatusCode.OK) Assert.True(JsonNode.DeepEquals(JsonNode.Parse(expected), answer), answer.ToJsonString());
        else Assert.Equal(("/api/v1/codes/INVALID_REQUEST", "urls", expected), ((string)answer["type"]!, (string)answer["errors"]![0]!["parameter"]!, (string)answer["errors"]![0]!["problem"]!));
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync($"/api/v1/documents/{new string('0', 64)}", ct)).StatusCode);
        Assert.Empty(stub.Requested);
    }

    [Fact]
    public async Task A_case_naming_a_document_waits_for_it_to_be_read_then_has_the_customer_on_it_as_a_hit()
    {
        var ct = TestContext.Current.CancellationToken;
        var customer = SyntheticCaseGenerator.Generate()[0];
        var name = customer.Subject.Names[0];
        var article = $"<html><body><article><p>〔本報記者／臺北報導〕被告{name}涉嫌詐欺，遭臺北地檢署提起公訴。</p><p>證人張文華到庭。</p></article></body></html>";
        using var gate = new ManualResetEventSlim();
        var stub = new WebStub(u =>
        {
            if (u.AbsolutePath == "/robots.txt") return (HttpStatusCode.NotFound, "text/plain", []);
            gate.Wait(TimeSpan.FromSeconds(30));
            return (HttpStatusCode.OK, "text/html", Encoding.UTF8.GetBytes(article));
        });
        await using var host = Offline(stub);
        using var client = host.CreateClient();
        var documentId = (string)JsonNode.Parse(await (await client.PostAsJsonAsync("/api/v1/documents", Urls("https://news.example.test/case/9"), ct)).Content.ReadAsStringAsync(ct))!["documents"]![0]!["receipt"]!["documentId"]!;
        object Item(string trigger, params string[] documentIds) => new { subjectRef = "s-page", triggerEventId = trigger, files = customer.Files, documentIds };

        var early = await client.PostAsJsonAsync("/api/v1/cases", Item("e-1", documentId), ct);
        Assert.Equal(HttpStatusCode.Conflict, early.StatusCode);
        var notReady = JsonNode.Parse(await early.Content.ReadAsStringAsync(ct))!;
        Assert.Equal(("/api/v1/codes/DOCUMENT_NOT_READY", documentId, "PENDING"), ((string)notReady["type"]!, (string)notReady["errors"]![0]!["documentId"]!, (string)notReady["errors"]![0]!["status"]!));
        using var noFiles = new MultipartFormDataContent { { new StringContent("s-page"), "subjectRef" }, { new StringContent("e-no-files"), "triggerEventId" }, { new StringContent(documentId), "documentIds" } };
        using var withoutFiles = await client.PostAsync("/api/v1/cases", noFiles, ct);
        Assert.Equal((HttpStatusCode.Conflict, "/api/v1/codes/DOCUMENT_NOT_READY"),
            (withoutFiles.StatusCode, (string?)JsonNode.Parse(await withoutFiles.Content.ReadAsStringAsync(ct))!["type"]));

        gate.Set();
        await Wait.UntilAsync(async () => JsonNode.Parse(await client.GetStringAsync($"/api/v1/documents/{documentId}", ct))!, p => (string?)p["status"] == "READ", "the page to be read", ct);
        var created = await client.PostAsJsonAsync("/api/v1/cases", Item("e-1", documentId), ct);
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var detail = JsonNode.Parse(await client.GetStringAsync(created.Headers.Location!.ToString(), ct))!["effective"]!;
        var hit = detail["result"]!["hits"]!.AsArray().Single(h => ((string)h!["profile"]!["profileKey"]!).StartsWith("WEB:", StringComparison.Ordinal))!;
        Assert.Equal(($"WEB:{documentId}-1", "ADVERSE_MEDIA", "DOCUMENT_READING", "INDICTED", "REVIEW"), ((string)hit["profile"]!["profileKey"]!, (string)hit["conditions"]![0]!["type"]!,
            (string)hit["conditions"]![0]!["basis"]!, (string)hit["conditions"]![0]!["legalStage"]!, (string)hit["pairResult"]!));
        Assert.Equal([("SOURCE_PAGE", true, name), ("SOURCE_PAGE", false, "張文華")],
            detail["result"]!["documents"]![0]!["persons"]!.AsArray().Select(p => ((string)p!["mode"]!, (bool)p["candidate"]!, (string)p["name"]!)));
        Assert.Equal(documentId, (string)detail["lineage"]!["documents"]![0]!["documentId"]!);

        using var form = new MultipartFormDataContent();
        foreach (var (file, text) in customer.Files) form.Add(new StringContent(text), "files", file);
        form.Add(new StringContent(documentId), "documentIds");
        var caseId = (string)JsonNode.Parse(await created.Content.ReadAsStringAsync(ct))!["caseId"]!;
        var reanalysed = await client.PostAsync($"/api/v1/cases/{caseId}/analyses", form, ct);
        Assert.Equal((HttpStatusCode.OK, 2), (reanalysed.StatusCode, (int)JsonNode.Parse(await reanalysed.Content.ReadAsStringAsync(ct))!["currentRevision"]!));
        Assert.Equal(documentId, (string)JsonNode.Parse(await client.GetStringAsync($"/api/v1/cases/{caseId}/revisions/2", ct))!["lineage"]!["documents"]![0]!["documentId"]!);

        var batchId = (string)JsonNode.Parse(await (await client.PostAsJsonAsync("/api/v1/batches", new[] { Item("e-3", documentId) }, ct)).Content.ReadAsStringAsync(ct))!["batchId"]!;
        var job = await Wait.UntilAsync(async () => JsonNode.Parse(await client.GetStringAsync($"/api/v1/batches/{batchId}?view=full", ct))!["items"]![0]!,
            i => (string?)i["status"] == "SUCCEEDED", "the batch item to succeed", ct);
        var batched = JsonNode.Parse(await client.GetStringAsync($"/api/v1/cases/{(string)job["caseId"]!}", ct))!["effective"]!["result"]!["hits"]!.AsArray();
        Assert.Contains(batched, h => (string?)h!["profile"]!["profileKey"] == $"WEB:{documentId}-1");

        foreach (var unknownId in new[] { new string('0', 64), documentId[..16] })
        {
            var unknown = await client.PostAsJsonAsync("/api/v1/cases", Item("e-2", unknownId), ct);
            Assert.Equal(HttpStatusCode.BadRequest, unknown.StatusCode);
            var unusable = JsonNode.Parse(await unknown.Content.ReadAsStringAsync(ct))!;
            Assert.Equal(("/api/v1/codes/DOCUMENT_UNUSABLE", unknownId, "NOT_FOUND"),
                ((string)unusable["type"]!, (string)unusable["errors"]![0]!["documentId"]!, (string)unusable["errors"]![0]!["status"]!));
        }
    }

    private static object Urls(params string[] urls) => new { urls };

    private Microsoft.AspNetCore.Mvc.Testing.WebApplicationFactory<Program> Offline(WebStub stub) =>
        api.WithWebHostBuilder(b => b.ConfigureTestServices(s => s.AddSingleton(new PoliteFetcher("test-agent", TimeSpan.Zero, WebStub.Dns(), stub))));
}

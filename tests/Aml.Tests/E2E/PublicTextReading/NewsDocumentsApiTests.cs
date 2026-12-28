using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json.Nodes;
using Aml.Infra.PublicTextReading.Web;
using Aml.Infra.PublicTextReading.Web.Fetch;
using Aml.Services.Ports;
using Aml.Services.PublicTextReading.Documents;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;

namespace Aml.Tests.E2E.PublicTextReading;

[EndToEnd(typeof(DocumentReceiver))]
public sealed class NewsDocumentsApiTests(ApiHost api) : IClassFixture<ApiHost>
{
    private const string Document = "<html><body><article><h1>詐欺案起訴</h1><p>被告王大明（男，45歲）涉嫌詐欺，遭臺北地檢署提起公訴。</p><p>證人李小華到庭。</p></article></body></html>";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_received_url_is_fetched_by_a_job_and_its_persons_are_returned_once_read()
    {
        var stub = Web();
        await using var host = Offline(stub);
        using var client = host.CreateClient();

        var posted = await client.PostAsJsonAsync("/api/v1/documents", Urls("https://News.Example.test/case/7?utm_source=feed#top"), Ct);
        Assert.Equal(HttpStatusCode.OK, posted.StatusCode);
        var queued = JsonNode.Parse(await posted.Content.ReadAsStringAsync(Ct))!["documents"]![0]!;
        var documentId = (string)queued["receipt"]!["documentId"]!;
        Assert.Equal(["documentId", "url", "status", "requestedAt", "problem", "fetchedAt"], queued["receipt"]!.AsObject().Select(p => p.Key));
        Assert.Equal(("https://news.example.test/case/7", "PENDING", (JsonNode?)null), ((string)queued["receipt"]!["url"]!, (string)queued["receipt"]!["status"]!, queued["rule"]));

        await AssertReadAsync(client, documentId);
        Assert.Equal(["/robots.txt", "/case/7"], stub.Requested);

        await AssertSummaryAsync(client, documentId);
        Assert.Equal(2, stub.Requested.Count);

        Assert.Equal("0a19321d829332193f4b2fdf8349753a4411e557bea94406edafde4397f92cbf", documentId);
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync($"/api/v1/documents/{documentId[..16]}", Ct)).StatusCode);
    }

    private static async Task AssertReadAsync(HttpClient client, string documentId)
    {
        var full = await Wait.UntilAsync(async () => JsonNode.Parse(await client.GetStringAsync($"/api/v1/documents/{documentId}?view=full", Ct))!,
            p => (string?)p["status"] != "PENDING", "the page to be read", Ct);
        Assert.Equal(("READ", "詐欺案起訴"), ((string)full["status"]!, (string)full["title"]!));
        var wang = full["persons"]![0]!;
        Assert.Equal(($"WEB:{documentId}-1", "王大明", "INDICTED", 45, "MALE"),
            ((string)wang["profileKey"]!, (string)wang["name"]!, (string)wang["stage"]!, (int)wang["statedAge"]!, (string)wang["statedGender"]!));
        Assert.Equal(["王大明", "李小華"], full["persons"]!.AsArray().Select(p => (string)p!["name"]!));
    }

    private static async Task AssertSummaryAsync(HttpClient client, string documentId)
    {
        var summary = JsonNode.Parse(await client.GetStringAsync($"/api/v1/documents/{documentId}", Ct))!;
        Assert.Null(summary["text"]);
        Assert.Equal((0, (JsonNode?)null), (summary["persons"]![0]!["identifiers"]!.AsArray().Count, summary["persons"]![0]!["statedAge"]));
        var again = await client.PostAsJsonAsync("/api/v1/documents", Urls("https://news.example.test/case/7"), Ct);
        Assert.Equal((HttpStatusCode.OK, "READ"), (again.StatusCode, (string?)JsonNode.Parse(await again.Content.ReadAsStringAsync(Ct))!["documents"]![0]!["receipt"]!["status"]));
    }

    [Fact]
    public async Task A_dead_document_job_is_named_on_the_document_and_a_rerun_of_its_batch_reads_the_document()
    {
        await using var host = BrokenOnce(Web());
        using var client = host.CreateClient();
        var posted = await client.PostAsJsonAsync("/api/v1/documents", Urls("https://news.example.test/case/11"), Ct);
        var documentId = (string)JsonNode.Parse(await posted.Content.ReadAsStringAsync(Ct))!["documents"]![0]!["receipt"]!["documentId"]!;

        var failed = await Wait.UntilAsync(async () => JsonNode.Parse(await client.GetStringAsync($"/api/v1/documents/{documentId}", Ct))!,
            p => (string?)p["status"] != "PENDING", "the page job to die", Ct);
        Assert.Equal(("FAILED", "EXCEPTION:InvalidOperationException"), ((string)failed["status"]!, (string)failed["problem"]!));
        var (jobId, batchId) = ((string)failed["jobId"]!, (string)failed["batchId"]!);
        var item = JsonNode.Parse(await client.GetStringAsync($"/api/v1/batches/{batchId}?view=full", Ct))!["items"]![0]!;
        Assert.Equal((jobId, "DEAD_LETTER"), ((string)item["jobId"]!, (string)item["status"]!));

        Assert.Equal(HttpStatusCode.OK, (await client.PostAsync($"/api/v1/batches/{batchId}/rerun", null, Ct)).StatusCode);

        var read = await Wait.UntilAsync(async () => JsonNode.Parse(await client.GetStringAsync($"/api/v1/documents/{documentId}", Ct))!,
            p => (string?)p["status"] == "READ", "the rerun to read the page", Ct);
        Assert.Equal((jobId, batchId), ((string)read["jobId"]!, (string)read["batchId"]!));
    }

    [Theory]
    [InlineData("""{"urls":["https://user:secret@news.example.test/a"]}""", HttpStatusCode.OK, """{"documents":[{"receipt":null,"rule":"a user name or password in the URL"}]}""")]
    [InlineData("""{"urls":[]}""", HttpStatusCode.BadRequest, "MISSING")]
    [InlineData("501", HttpStatusCode.BadRequest, "COUNT")]
    public async Task A_url_that_cannot_be_fetched_is_an_entry_naming_the_rule_and_a_request_without_urls_or_over_the_cap_is_refused(string body, HttpStatusCode status, string expected)
    {
        var stub = new WebStub(_ => (HttpStatusCode.OK, "text/html", Encoding.UTF8.GetBytes(Document)));
        await using var host = Offline(stub);
        using var client = host.CreateClient();
        if (body == "501") body = System.Text.Json.JsonSerializer.Serialize(new { urls = Enumerable.Range(1, 501).Select(i => $"https://news.example.test/{i}") });

        var response = await client.PostAsync("/api/v1/documents", new StringContent(body, Encoding.UTF8, "application/json"), Ct);

        var answer = JsonNode.Parse(await response.Content.ReadAsStringAsync(Ct))!;
        Assert.Equal(status, response.StatusCode);
        if (status == HttpStatusCode.OK) Assert.True(JsonNode.DeepEquals(JsonNode.Parse(expected), answer), answer.ToJsonString());
        else Assert.Equal(("/api/v1/codes/INVALID_REQUEST", "urls", expected), ((string)answer["type"]!, (string)answer["errors"]![0]!["parameter"]!, (string)answer["errors"]![0]!["problem"]!));
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync($"/api/v1/documents/{new string('0', 64)}", Ct)).StatusCode);
        Assert.Empty(stub.Requested);
    }

    private static object Urls(params string[] urls) => new { urls };

    private static WebStub Web() =>
        new(u => u.AbsolutePath == "/robots.txt" ? (HttpStatusCode.NotFound, "text/plain", []) : (HttpStatusCode.OK, "text/html", Encoding.UTF8.GetBytes(Document)));

    private Microsoft.AspNetCore.Mvc.Testing.WebApplicationFactory<Program> Offline(WebStub stub) =>
        api.WithWebHostBuilder(b => b.ConfigureTestServices(s => s.AddSingleton(new PoliteFetcher("test-agent", TimeSpan.Zero, WebStub.Dns(), stub))));

    private Microsoft.AspNetCore.Mvc.Testing.WebApplicationFactory<Program> BrokenOnce(WebStub stub)
    {
        var breaks = 1;
        return api.WithWebHostBuilder(b =>
        {
            b.UseSetting("Batch:MaxAttempts", "1");
            b.ConfigureTestServices(s =>
            {
                var fetcher = new PoliteFetcher("test-agent", TimeSpan.Zero, WebStub.Dns(), stub);
                s.AddSingleton<IWebPages>(new FakeWebPages((url, token) =>
                    Interlocked.Exchange(ref breaks, 0) == 1 ? throw new InvalidOperationException("reader broke") : WebPages.ReadAsync(fetcher, url, token)));
            });
        });
    }
}

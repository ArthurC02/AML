using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json.Nodes;
using Aml.Infra.PublicTextReading.Web.Fetch;
using Aml.Services.PublicTextReading.Documents;
using Aml.Tests.Synthetic;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;

namespace Aml.Tests.E2E.PublicTextReading;

[EndToEnd(typeof(DocumentReceiver))]
public sealed class CaseNamingDocumentApiTests(ApiHost api) : IClassFixture<ApiHost>
{
    private static readonly string[] Urls = ["https://news.example.test/case/9"];
    private readonly SyntheticCase _customer = SyntheticCaseGenerator.Generate()[0];

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private string Name => _customer.Subject.Names[0];

    private object Item(string trigger, params string[] documentIds) => new { subjectRef = "s-page", triggerEventId = trigger, files = _customer.Files, documentIds };

    private WebStub HeldArticle(ManualResetEventSlim gate) => new(u =>
    {
        if (u.AbsolutePath == "/robots.txt") return (HttpStatusCode.NotFound, "text/plain", []);
        gate.Wait(TimeSpan.FromSeconds(30));
        return (HttpStatusCode.OK, "text/html", Encoding.UTF8.GetBytes(
            $"<html><body><article><p>〔本報記者／臺北報導〕被告{Name}涉嫌詐欺，遭臺北地檢署提起公訴。</p><p>證人張文華到庭。</p></article></body></html>"));
    });

    [Fact]
    public async Task A_case_naming_a_document_waits_for_it_to_be_read_then_has_the_customer_on_it_as_an_alert()
    {
        using var gate = new ManualResetEventSlim();
        await using var host = api.WithWebHostBuilder(b => b.ConfigureTestServices(s => s.AddSingleton(new PoliteFetcher("test-agent", TimeSpan.Zero, WebStub.Dns(), HeldArticle(gate)))));
        using var client = host.CreateClient();
        var documentId = (string)JsonNode.Parse(await (await client.PostAsJsonAsync("/api/v1/documents", new { urls = Urls }, Ct)).Content.ReadAsStringAsync(Ct))!["documents"]![0]!["receipt"]!["documentId"]!;

        await AssertNotReadyAsync(client, documentId);

        gate.Set();
        await Wait.UntilAsync(async () => JsonNode.Parse(await client.GetStringAsync($"/api/v1/documents/{documentId}", Ct))!, p => (string?)p["status"] == "READ", "the page to be read", Ct);
        var created = await client.PostAsJsonAsync("/api/v1/cases", Item("e-1", documentId), Ct);
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        await AssertAlertAsync(client, created.Headers.Location!.ToString(), documentId);
        await AssertReanalysedAsync(client, (string)JsonNode.Parse(await created.Content.ReadAsStringAsync(Ct))!["caseId"]!, documentId);
        await AssertBatchedAsync(client, documentId);

        foreach (var unknownId in new[] { new string('0', 64), documentId[..16] }) await AssertUnusableAsync(client, unknownId);
    }

    private async Task AssertNotReadyAsync(HttpClient client, string documentId)
    {
        var early = await client.PostAsJsonAsync("/api/v1/cases", Item("e-1", documentId), Ct);
        Assert.Equal(HttpStatusCode.Conflict, early.StatusCode);
        var notReady = JsonNode.Parse(await early.Content.ReadAsStringAsync(Ct))!;
        Assert.Equal(("/api/v1/codes/DOCUMENT_NOT_READY", documentId, "PENDING"), ((string)notReady["type"]!, (string)notReady["errors"]![0]!["documentId"]!, (string)notReady["errors"]![0]!["status"]!));
        using var noFiles = new MultipartFormDataContent { { new StringContent("s-page"), "subjectRef" }, { new StringContent("e-no-files"), "triggerEventId" }, { new StringContent(documentId), "documentIds" } };
        using var withoutFiles = await client.PostAsync("/api/v1/cases", noFiles, Ct);
        Assert.Equal((HttpStatusCode.Conflict, "/api/v1/codes/DOCUMENT_NOT_READY"),
            (withoutFiles.StatusCode, (string?)JsonNode.Parse(await withoutFiles.Content.ReadAsStringAsync(Ct))!["type"]));
    }

    private async Task AssertAlertAsync(HttpClient client, string location, string documentId)
    {
        var detail = JsonNode.Parse(await client.GetStringAsync(location, Ct))!["effective"]!;
        var alert = detail["result"]!["alerts"]!.AsArray().Single(h => ((string)h!["profile"]!["profileKey"]!).StartsWith("WEB:", StringComparison.Ordinal))!;
        Assert.Equal(($"WEB:{documentId}-1", "ADVERSE_MEDIA", "DOCUMENT_READING", "INDICTED", "REVIEW"), ((string)alert["profile"]!["profileKey"]!, (string)alert["conditions"]![0]!["type"]!,
            (string)alert["conditions"]![0]!["basis"]!, (string)alert["conditions"]![0]!["legalStage"]!, (string)alert["pairResult"]!));
        Assert.Equal([("SOURCE_PAGE", true, Name), ("SOURCE_PAGE", false, "張文華")],
            detail["result"]!["documents"]![0]!["persons"]!.AsArray().Select(p => ((string)p!["mode"]!, (bool)p["candidate"]!, (string)p["name"]!)));
        Assert.Equal(documentId, (string)detail["lineage"]!["documents"]![0]!["documentId"]!);
    }

    private async Task AssertReanalysedAsync(HttpClient client, string caseId, string documentId)
    {
        using var form = new MultipartFormDataContent();
        foreach (var (file, text) in _customer.Files) form.Add(new StringContent(text), "files", file);
        form.Add(new StringContent(documentId), "documentIds");
        var reanalysed = await client.PostAsync($"/api/v1/cases/{caseId}/analyses", form, Ct);
        Assert.Equal((HttpStatusCode.OK, 2), (reanalysed.StatusCode, (int)JsonNode.Parse(await reanalysed.Content.ReadAsStringAsync(Ct))!["currentRevision"]!));
        Assert.Equal(documentId, (string)JsonNode.Parse(await client.GetStringAsync($"/api/v1/cases/{caseId}/revisions/2", Ct))!["lineage"]!["documents"]![0]!["documentId"]!);
    }

    private async Task AssertBatchedAsync(HttpClient client, string documentId)
    {
        var batchId = (string)JsonNode.Parse(await (await client.PostAsJsonAsync("/api/v1/batches", new[] { Item("e-3", documentId) }, Ct)).Content.ReadAsStringAsync(Ct))!["batchId"]!;
        var job = await Wait.UntilAsync(async () => JsonNode.Parse(await client.GetStringAsync($"/api/v1/batches/{batchId}?view=full", Ct))!["items"]![0]!,
            i => (string?)i["status"] == "SUCCEEDED", "the batch item to succeed", Ct);
        var batched = JsonNode.Parse(await client.GetStringAsync($"/api/v1/cases/{(string)job["caseId"]!}", Ct))!["effective"]!["result"]!["alerts"]!.AsArray();
        Assert.Contains(batched, h => (string?)h!["profile"]!["profileKey"] == $"WEB:{documentId}-1");
    }

    private async Task AssertUnusableAsync(HttpClient client, string unknownId)
    {
        var unknown = await client.PostAsJsonAsync("/api/v1/cases", Item("e-2", unknownId), Ct);
        Assert.Equal(HttpStatusCode.BadRequest, unknown.StatusCode);
        var unusable = JsonNode.Parse(await unknown.Content.ReadAsStringAsync(Ct))!;
        Assert.Equal(("/api/v1/codes/DOCUMENT_UNUSABLE", unknownId, "NOT_FOUND"),
            ((string)unusable["type"]!, (string)unusable["errors"]![0]!["documentId"]!, (string)unusable["errors"]![0]!["status"]!));
    }
}

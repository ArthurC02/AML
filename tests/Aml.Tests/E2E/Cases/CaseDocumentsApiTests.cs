using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using Aml.Services.Cases.CaseJobs;
using Aml.Tests.Synthetic;
using Microsoft.AspNetCore.Mvc.Testing;
using static Aml.Tests.ApiCalls;

namespace Aml.Tests.E2E.Cases;

[EndToEnd(typeof(CaseDocumentsService))]
public sealed class CaseDocumentsApiTests : IDisposable
{
    private const string Site = "https://news.example.test";

    private static readonly SyntheticCase Customer = SyntheticCaseGenerator.Generate()[0];

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private readonly ManualResetEventSlim _slowPages = new();
    private readonly WebStub _site;
    private readonly ApiHost _api = new();
    private readonly WebApplicationFactory<Program> _host;
    private readonly HttpClient _client;

    public CaseDocumentsApiTests()
    {
        _site = ArticleSite.Of(_slowPages, ArticleSite.Indicted(Customer.Subject.Names[0]), "證人張文華到庭。");
        _host = _api.With(s => s.AddSite(_site), ("Batch:RetryDelay", "00:00:00.050"));
        _client = _host.CreateClient();
    }

    public void Dispose()
    {
        _slowPages.Set();
        _client.Dispose();
        _host.Dispose();
        _api.Dispose();
    }

    private static object Item(string trigger, params string[] pageUrls) => new { subjectRef = "s-urls", triggerEventId = trigger, files = Customer.Files, pageUrls };

    private static MultipartFormDataContent UrlForm(string trigger, string[] urls, IReadOnlyDictionary<string, string>? files = null) =>
        CaseForm("s-urls", trigger, files ?? Customer.Files, [.. urls.Select(u => ("pageUrls", u))]);

    private async Task<List<(string?, string?, string?)>> OutcomesAsync(string caseId, int revision) =>
        [.. (await _client.GetNodeAsync($"/api/v1/cases/{caseId}/revisions/{revision}")).NodeAt("result/requestedDocuments")!.AsArray().Select(p => (p.At("documentId"), p.At("status"), p.At("use")))];

    [Fact]
    public async Task A_case_with_urls_is_analysed_first_and_the_documents_still_being_read_come_as_a_new_revision()
    {
        var (fast, slow) = ($"{Site}/fast/1", $"{Site}/slow/2");
        var (fastId, slowId) = (DocumentId.Of(fast).ToString(), DocumentId.Of(slow).ToString());
        await _client.FinishedCaseAsync(await _client.AnalysedIdAsync(_client.PostAsync("/api/v1/cases", UrlForm("e-urls-0", [fast]), Ct)));

        var analysed = await _client.AnalysedAsync(_client.PostAsJsonAsync("/api/v1/cases", Item("e-urls-1", fast, slow), Ct));

        Assert.Equal(("1", "RUNNING", "READ_NEWS"), (analysed.At("currentRevision"), analysed.At("progress/state"), analysed.At("progress/step")));
        var caseId = analysed.At("caseId")!;
        Assert.Equal([(fastId, "READ", "PINNED"), (slowId, "PENDING", null)], await OutcomesAsync(caseId, 1));

        _slowPages.Set();
        Assert.Equal("2", (await _client.FinishedCaseAsync(caseId)).At("currentRevision"));
        var full = await _client.GetNodeAsync($"/api/v1/cases/{caseId}");
        Assert.Equal("2", full.At("effective/revision"));
        AssertAlertOf(slowId, full);
        Assert.Equal([(fastId, "READ", "PINNED"), (slowId, "READ", "PINNED")], await OutcomesAsync(caseId, 2));
    }

    private static void AssertAlertOf(string documentId, JsonNode detail)
    {
        var alert = detail.NodeAt("effective/result/alerts")!.AsArray().Single(a => a.At("profile/profileKey") == $"WEB:{documentId}-1");
        Assert.Equal(("ADVERSE_MEDIA", "DOCUMENT_READING", "INDICTED", "REVIEW"),
            (alert.At("conditions/0/type"), alert.At("conditions/0/basis"), alert.At("conditions/0/legalStage"), alert.At("pairResult")));
        var page = detail.NodeAt("effective/result/documents")!.AsArray().Single(d => d.At("documentId") == documentId);
        Assert.Equal([("SOURCE_PAGE", "true", Customer.Subject.Names[0]), ("SOURCE_PAGE", "false", "張文華")],
            page.NodeAt("persons")!.AsArray().Select(p => (p.At("mode")!, p.At("candidate")!, p.At("name")!)));
        Assert.Contains(detail.NodeAt("effective/lineage/documents")!.AsArray(), d => d.At("documentId") == documentId);
    }

    [Fact]
    public async Task A_form_with_urls_sent_again_returns_the_existing_case_and_its_one_job()
    {
        string[] urls = [$"{Site}/slow/again"];

        var first = await _client.PostAsync("/api/v1/cases", UrlForm("e-urls-again", urls), Ct).JsonAsync(HttpStatusCode.Accepted);
        var second = await _client.PostAsync("/api/v1/cases", UrlForm("e-urls-again", urls), Ct).JsonAsync(HttpStatusCode.Accepted);

        Assert.Equal(first.At("caseId"), second.At("caseId"));
        Assert.Equal(1L, await _host.CountAsync("job WHERE job_type = 'ANALYZE_CASE'"));
    }

    private async Task AssertNothingSubmittedAsync(string trigger)
    {
        Assert.Equal(0L, await _host.CountAsync("document"));
        Assert.Empty(_site.Requested);
        Assert.Empty((await _client.PostAsJsonAsync("/api/v1/cases/search", new { triggerEventId = trigger }, Ct).JsonAsync())["items"]!.AsArray());
    }

    [Theory]
    [InlineData("json", "https://user:secret@news.example.test/a", """{"parameter":"pageUrls","index":1,"rule":"a user name or password in the URL"}""")]
    [InlineData("form", "ftp://news.example.test/a", """{"parameter":"pageUrls","index":1,"rule":"not http or https"}""")]
    [InlineData("json", "501", """{"parameter":"pageUrls","problem":"COUNT"}""")]
    [InlineData("json", "http://news.example.test:8080/a", """{"parameter":"pageUrls","index":1,"rule":"a port other than 80 or 443"}""")]
    public async Task A_url_that_breaks_a_rule_or_too_many_refuse_the_whole_request(string how, string url, string error)
    {
        var trigger = $"e-refused-{how}-{url.Length}";
        string[] urls = url == "501" ? [.. Enumerable.Range(1, 501).Select(i => $"{Site}/n/{i}")] : [$"{Site}/ok", url];
        HttpContent body = how == "form" ? UrlForm(trigger, urls) : JsonContent.Create(Item(trigger, urls));

        var problem = await _client.PostAsync("/api/v1/cases", body, Ct).JsonAsync(HttpStatusCode.BadRequest);

        Assert.Equal("/api/v1/codes/INVALID_REQUEST", problem.At("type"));
        Assert.True(JsonNode.DeepEquals(JsonNode.Parse(error), problem.NodeAt("errors/0")), problem.ToJsonString());
        Assert.DoesNotContain(url == "501" ? Site : url, problem.ToJsonString(), StringComparison.Ordinal);
        await AssertNothingSubmittedAsync(trigger);
    }

    [Theory]
    [InlineData("form", "UNSUPPORTED_FILE")]
    [InlineData("json", "INPUT_UNREADABLE")]
    public async Task A_request_refused_for_a_file_submits_none_of_its_urls(string how, string code)
    {
        var (trigger, url) = ($"e-file-{how}", $"{Site}/file/{how}");
        var files = Customer.Files.ToDictionary();
        files[how == "form" ? "附件.pdf" : files.Keys.Single(k => k.StartsWith("案件資訊", StringComparison.Ordinal))] = "no table";

        HttpContent body = how == "form" ? UrlForm(trigger, [url], files) : JsonContent.Create(new { subjectRef = "s-urls", triggerEventId = trigger, files, pageUrls = new List<string> { url } });
        var problem = await _client.PostAsync("/api/v1/cases", body, Ct).JsonAsync(HttpStatusCode.BadRequest);

        Assert.Equal($"/api/v1/codes/{code}", problem.At("type"));
        await AssertNothingSubmittedAsync(trigger);
    }
}

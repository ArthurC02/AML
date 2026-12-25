using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json.Nodes;
using Aml.Infra.PublicTextReading.Web.Fetch;
using Aml.Services.Cases.CaseJobs;
using Aml.Tests.Synthetic;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;

namespace Aml.Tests.E2E.Cases;

/// <summary>
/// A Case given URLs (pageUrls, external-sources.md#received-url-source-2) through the API: analysed at once with the pages
/// already read, the others pinned by its PIN_CASE_PAGES job as a new revision once their fetches end. The web is served from
/// memory; one page's fetch waits until the test lets it answer.
/// </summary>
[EndToEnd(typeof(CasePagesService))]
public sealed class CasePagesApiTests(ApiHost api) : IClassFixture<ApiHost>
{
    private const string Site = "https://news.example.test";

    private static readonly SyntheticCase Customer = SyntheticCaseGenerator.Generate()[0];

    private static byte[] Article(string name) =>
        Encoding.UTF8.GetBytes($"<html><body><article><p>〔本報記者／臺北報導〕被告{name}涉嫌詐欺，遭臺北地檢署提起公訴。</p><p>證人張文華到庭。</p></article></body></html>");

    // Every page answers the article; a path starting /slow/ waits for the gate.
    private static WebStub Web(ManualResetEventSlim gate) => new(u =>
    {
        if (u.AbsolutePath == "/robots.txt") return (HttpStatusCode.NotFound, "text/plain", []);
        if (u.AbsolutePath.StartsWith("/slow/", StringComparison.Ordinal)) gate.Wait(TimeSpan.FromSeconds(30));
        return (HttpStatusCode.OK, "text/html", Article(Customer.Subject.Names[0]));
    });

    private Microsoft.AspNetCore.Mvc.Testing.WebApplicationFactory<Program> Offline(WebStub stub) =>
        api.WithWebHostBuilder(b =>
        {
            b.UseSetting("Batch:RetryDelay", "00:00:00.050");
            b.ConfigureTestServices(s => s.AddSingleton(new PoliteFetcher("test-agent", TimeSpan.Zero, WebStub.Dns(), stub)));
        });

    private static object Item(string trigger, params string[] pageUrls) => new { subjectRef = "s-urls", triggerEventId = trigger, files = Customer.Files, pageUrls };

    // Page 1 is read ahead; page 2's fetch waits: the Case answers at once with revision 1 (page 1 pinned, page 2 being read),
    // then its job writes revision 2 with both. A second Case, both pages now read, pins both at once and has no job.
    [Fact]
    public async Task A_case_with_urls_is_analysed_at_once_and_the_pages_still_being_read_come_as_a_new_revision()
    {
        var ct = TestContext.Current.CancellationToken;
        using var gate = new ManualResetEventSlim();
        await using var host = Offline(Web(gate));
        using var client = host.CreateClient();
        var (fast, slow) = ($"{Site}/fast/1", $"{Site}/slow/2");
        var (fastId, slowId) = (PageId.Of(fast).ToString(), PageId.Of(slow).ToString());
        await client.PostAsJsonAsync("/api/v1/pages", new { urls = new[] { fast } }, ct);
        await Wait.UntilAsync(async () => JsonNode.Parse(await client.GetStringAsync($"/api/v1/pages/{fastId}", ct))!, p => (string?)p["status"] == "READ", "page 1 to be read", ct);

        using var created = await client.PostAsJsonAsync("/api/v1/cases", Item("e-urls-1", fast, slow), ct);

        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var answer = JsonNode.Parse(await created.Content.ReadAsStringAsync(ct))!;
        Assert.Equal((1, 1, 1, 0), ((int)answer["currentRevision"]!, (int)answer["pageUrls"]!["pinned"]!, (int)answer["pageUrls"]!["pending"]!, (int)answer["pageUrls"]!["notRead"]!));
        Assert.True((string?)answer["pageReading"]!["status"] is "PENDING" or "RUNNING", answer.ToJsonString());
        var caseId = (string)answer["caseId"]!;
        var first = JsonNode.Parse(await client.GetStringAsync($"/api/v1/cases/{caseId}/revisions/1", ct))!["result"]!;
        Assert.Equal([(fastId, "READ", "PINNED"), (slowId, "PENDING", null)], Outcomes(first));

        gate.Set();
        var summary = await Wait.UntilAsync(async () => JsonNode.Parse(await client.GetStringAsync($"/api/v1/cases/{caseId}?view=summary", ct))!,
            s => (string?)s["pageReading"]!["status"] == "SUCCEEDED", "the Case's page job to succeed", ct);

        Assert.Equal((2, 2, (JsonNode?)null), ((int)summary["currentRevision"]!, (int)summary["pageReading"]!["revision"]!, summary["pageUrls"]));
        var full = JsonNode.Parse(await client.GetStringAsync($"/api/v1/cases/{caseId}", ct))!;
        Assert.Equal("SUCCEEDED", (string)full["pageReading"]!["status"]!);
        Assert.Equal([(fastId, "READ", "PINNED"), (slowId, "READ", "PINNED")], Outcomes(full["effective"]!["result"]!));
        Assert.Contains(full["effective"]!["result"]!["hits"]!.AsArray(), h => (string?)h!["profile"]!["profileKey"] == $"WEB:{slowId}-1");

        // As a multipart form, a repeated field: both pages read, both pinned in revision 1, no job.
        using var form = new MultipartFormDataContent { { new StringContent("s-urls"), "subjectRef" }, { new StringContent("e-urls-2"), "triggerEventId" } };
        foreach (var (file, text) in Customer.Files) form.Add(new StringContent(text), "files", file);
        foreach (var url in new[] { fast, slow }) form.Add(new StringContent(url), "pageUrls");
        using var both = await client.PostAsync("/api/v1/cases", form, ct);
        var read = JsonNode.Parse(await both.Content.ReadAsStringAsync(ct))!;
        Assert.Equal((HttpStatusCode.Created, 2, 0, 0, (JsonNode?)null), (both.StatusCode, (int)read["pageUrls"]!["pinned"]!, (int)read["pageUrls"]!["pending"]!, (int)read["pageUrls"]!["notRead"]!, read["pageReading"]));
    }

    // The same form sent again (same trigger and subject, same pageUrls): the Case that exists, 200, its one job shown, none
    // queued again; the counts only in the answer that created it.
    [Fact]
    public async Task A_form_with_urls_sent_again_returns_the_existing_case_and_its_one_job()
    {
        var ct = TestContext.Current.CancellationToken;
        using var gate = new ManualResetEventSlim();
        await using var host = Offline(Web(gate));
        using var client = host.CreateClient();
        var slow = $"{Site}/slow/again";

        using var created = await client.PostAsync("/api/v1/cases", Form("e-urls-again", [slow]), ct);
        using var again = await client.PostAsync("/api/v1/cases", Form("e-urls-again", [slow]), ct);

        var (first, second) = (JsonNode.Parse(await created.Content.ReadAsStringAsync(ct))!, JsonNode.Parse(await again.Content.ReadAsStringAsync(ct))!);
        gate.Set();
        Assert.Equal((HttpStatusCode.Created, HttpStatusCode.OK), (created.StatusCode, again.StatusCode));
        Assert.Equal((string?)first["caseId"], (string?)second["caseId"]);
        Assert.Equal((0, 1, 0), ((int)first["pageUrls"]!["pinned"]!, (int)first["pageUrls"]!["pending"]!, (int)first["pageUrls"]!["notRead"]!));
        Assert.Null(second["pageUrls"]);
        Assert.Equal((string?)first["pageReading"]!["jobId"], (string?)second["pageReading"]!["jobId"]);
        Assert.Equal((string?)first["pageReading"]!["batchId"], (string?)second["pageReading"]!["batchId"]);
        var batch = JsonNode.Parse(await client.GetStringAsync($"/api/v1/batches/{(string)second["pageReading"]!["batchId"]!}?view=full", ct))!;
        Assert.Single(batch["items"]!.AsArray());
    }

    // A batch item's URLs are taken at submission: its job carries the pages read, and its Case's job pins the rest.
    [Fact]
    public async Task A_batch_item_with_urls_gets_its_pages_still_being_read_as_a_new_revision()
    {
        var ct = TestContext.Current.CancellationToken;
        using var gate = new ManualResetEventSlim();
        await using var host = Offline(Web(gate));
        using var client = host.CreateClient();
        var slow = $"{Site}/slow/batch";

        using var submitted = await client.PostAsJsonAsync("/api/v1/batches", new[] { Item("e-urls-batch", slow) }, ct);
        Assert.Equal(HttpStatusCode.Accepted, submitted.StatusCode);
        var batchId = (string)JsonNode.Parse(await submitted.Content.ReadAsStringAsync(ct))!["batchId"]!;
        var item = await Wait.UntilAsync(async () => JsonNode.Parse(await client.GetStringAsync($"/api/v1/batches/{batchId}?view=full", ct))!["items"]![0]!,
            i => (string?)i["status"] == "SUCCEEDED", "the batch item to succeed", ct);
        var caseId = (string)item["caseId"]!;
        Assert.Equal([(PageId.Of(slow).ToString(), "PENDING", null)], Outcomes(JsonNode.Parse(await client.GetStringAsync($"/api/v1/cases/{caseId}/revisions/1", ct))!["result"]!));

        gate.Set();
        var summary = await Wait.UntilAsync(async () => JsonNode.Parse(await client.GetStringAsync($"/api/v1/cases/{caseId}?view=summary", ct))!,
            s => (string?)s["pageReading"]?["status"] == "SUCCEEDED", "the Case's page job to succeed", ct);

        Assert.Equal(2, (int)summary["pageReading"]!["revision"]!);
        Assert.Equal([(PageId.Of(slow).ToString(), "READ", "PINNED")], Outcomes(JsonNode.Parse(await client.GetStringAsync($"/api/v1/cases/{caseId}/revisions/2", ct))!["result"]!));
    }

    // A URL that breaks a rule, or more than 500, refuses the whole request naming the index and the rule, never the URL:
    // nothing fetched, no Case.
    [Theory]
    [InlineData("json", "https://user:secret@news.example.test/a", "{\"parameter\":\"pageUrls\",\"index\":1,\"rule\":\"a user name or password in the URL\"}")]
    [InlineData("form", "ftp://news.example.test/a", "{\"parameter\":\"pageUrls\",\"index\":1,\"rule\":\"not http or https\"}")]
    [InlineData("json", "501", "{\"parameter\":\"pageUrls\",\"problem\":\"COUNT\"}")]
    [InlineData("batch", "http://news.example.test:8080/a", "{\"item\":0,\"error\":{\"parameter\":\"pageUrls\",\"index\":1,\"rule\":\"a port other than 80 or 443\"}}")]
    public async Task A_url_that_breaks_a_rule_or_too_many_refuse_the_whole_request(string how, string url, string error)
    {
        var ct = TestContext.Current.CancellationToken;
        using var gate = new ManualResetEventSlim(true);
        var stub = Web(gate);
        await using var host = Offline(stub);
        using var client = host.CreateClient();
        var trigger = $"e-refused-{how}-{url.Length}";
        string[] urls = url == "501" ? [.. Enumerable.Range(1, 501).Select(i => $"{Site}/n/{i}")] : [$"{Site}/ok", url];

        using HttpContent body = how switch
        {
            "form" => Form(trigger, urls),
            "batch" => JsonContent.Create(new[] { Item(trigger, urls) }),
            _ => JsonContent.Create(Item(trigger, urls)),
        };
        using var response = await client.PostAsync(how == "batch" ? "/api/v1/batches" : "/api/v1/cases", body, ct);

        var problem = JsonNode.Parse(await response.Content.ReadAsStringAsync(ct))!;
        Assert.Equal((HttpStatusCode.BadRequest, "/api/v1/codes/INVALID_REQUEST"), (response.StatusCode, (string)problem["type"]!));
        Assert.True(JsonNode.DeepEquals(JsonNode.Parse(error), problem["errors"]![0]), problem.ToJsonString());
        Assert.DoesNotContain(url == "501" ? Site : url, problem.ToJsonString(), StringComparison.Ordinal);
        // The valid URLs were not submitted: no page stored. The fixture's database (and its job table) is shared by every
        // test's host, so this host's worker may fetch other tests' pages: only this test's own paths are its to check.
        string[] valid = url == "501" ? urls : [urls[0]];
        foreach (var u in new[] { valid[0], valid[^1] }.Distinct())
        {
            using var page = await client.GetAsync($"/api/v1/pages/{PageId.Of(u)}", ct);
            Assert.Equal(HttpStatusCode.NotFound, page.StatusCode);
        }
        // Nothing of this request is fetched, the refused URL included wherever it parses as a URI.
        var own = urls.Select(u => Uri.TryCreate(u, UriKind.Absolute, out var parsed) ? parsed.AbsolutePath : null).OfType<string>().ToHashSet(StringComparer.Ordinal);
        Assert.DoesNotContain(stub.Requested, own.Contains);
        Assert.Equal("""{"items":[]}""", await CasesOfAsync(client, trigger, ct));
    }

    // Valid URLs beside a file the request cannot take: every check of the request comes before its URLs are submitted, so it
    // is refused with the file's own problem, no URL is submitted (no page stored, nothing fetched) and no Case exists.
    [Theory]
    [InlineData("json", "type", "UNSUPPORTED_FILE")]
    [InlineData("form", "type", "UNSUPPORTED_FILE")]
    [InlineData("json", "unreadable", "INPUT_UNREADABLE")]
    [InlineData("form", "unreadable", "INPUT_UNREADABLE")]
    public async Task A_request_refused_for_a_file_submits_none_of_its_urls(string how, string file, string code)
    {
        var ct = TestContext.Current.CancellationToken;
        using var gate = new ManualResetEventSlim(true);
        var stub = Web(gate);
        await using var host = Offline(stub);
        using var client = host.CreateClient();
        var trigger = $"e-file-{how}-{file}";
        var url = $"{Site}/file/{how}-{file}";
        var files = Customer.Files.ToDictionary(f => f.Key, f => f.Value);
        if (file == "type") files["附件.pdf"] = "not a case file";
        else files[files.Keys.Single(k => k.StartsWith("案件資訊", StringComparison.Ordinal))] = "no table";

        using HttpContent body = how == "form" ? Form(trigger, [url], files) : JsonContent.Create(new { subjectRef = "s-urls", triggerEventId = trigger, files, pageUrls = new[] { url } });
        using var response = await client.PostAsync("/api/v1/cases", body, ct);

        var problem = JsonNode.Parse(await response.Content.ReadAsStringAsync(ct))!;
        Assert.Equal((HttpStatusCode.BadRequest, $"/api/v1/codes/{code}"), (response.StatusCode, (string?)problem["type"]));
        using var page = await client.GetAsync($"/api/v1/pages/{PageId.Of(url)}", ct);
        Assert.Equal(HttpStatusCode.NotFound, page.StatusCode);
        // The fixture's database (and its job table) is shared by every test's host, so this host's worker may fetch other
        // tests' pages: only this test's own URL is its to check.
        Assert.DoesNotContain(new Uri(url).AbsolutePath, stub.Requested);
        Assert.Equal("""{"items":[]}""", await CasesOfAsync(client, trigger, ct));
    }

    private static async Task<string> CasesOfAsync(HttpClient client, string trigger, CancellationToken ct)
    {
        using var found = await client.PostAsJsonAsync("/api/v1/cases/search", new { triggerEventId = trigger }, ct);
        return await found.Content.ReadAsStringAsync(ct);
    }

    private static MultipartFormDataContent Form(string trigger, IEnumerable<string> urls, IReadOnlyDictionary<string, string>? files = null)
    {
        var form = new MultipartFormDataContent { { new StringContent("s-urls"), "subjectRef" }, { new StringContent(trigger), "triggerEventId" } };
        foreach (var (file, text) in files ?? Customer.Files) form.Add(new StringContent(text), "files", file);
        foreach (var url in urls) form.Add(new StringContent(url), "pageUrls");
        return form;
    }

    private static List<(string, string?, string?)> Outcomes(JsonNode result) =>
        [.. result["requestedPages"]!.AsArray().Select(p => ((string)p!["pageId"]!, (string?)p["status"], (string?)p["use"]))];
}

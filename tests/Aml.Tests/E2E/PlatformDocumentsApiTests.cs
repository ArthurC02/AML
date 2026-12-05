using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Aml.Core.Cases;
using Aml.Core.Pages;
using Aml.Core.Screening.Stage;
using Aml.Infra.Jobs;
using Aml.Infra.Persistence.Repositories;
using Aml.Infra.Web;
using Aml.Services;
using Dapper;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Aml.Tests.E2E;

/// <summary>
/// readUrl and getDocument on the platform's host (platform-contract.md): a URL queued, fetched by the platform's own
/// FETCH_PAGE job and read as the one-application PageService reads it; a fresh page answered at once; the URL rules; only
/// a page id's shape looked up; the platform's database holding page and job rows only; nothing of a URL or a page in its
/// logs; a body over the limit answered without a server error.
/// </summary>
public sealed class PlatformDocumentsApiTests
{
    private static readonly DateTimeOffset T0 = new(2026, 12, 5, 0, 0, 0, TimeSpan.Zero);

    private sealed class Model(string name, LegalStage? stage) : IStageReader
    {
        public string Name => name;
        public StageAnswer? Read(string text, IReadOnlyList<string> names) => stage is { } s ? new(s) : null;
    }

    private static string Article(string marker = "") =>
        $"<html><body><article><h1>詐欺案起訴</h1><p>被告張文華（男，45歲）涉嫌詐欺{marker}，遭臺北地檢署提起公訴。</p><p>證人李小華到庭。</p></article></body></html>";

    private static WebStub Web(string article) =>
        new(u => u.AbsolutePath == "/robots.txt" ? (HttpStatusCode.NotFound, "text/plain", []) : (HttpStatusCode.OK, "text/html", Encoding.UTF8.GetBytes(article)));

    private static PlatformHost Platform(WebStub web, TimeProvider clock, IStageReader reader, string logLevel = "Warning", ILoggerProvider? log = null,
        params (string, string)[] settings) =>
        new(s =>
        {
            s.AddSingleton(clock).AddSingleton(reader).AddSingleton(new PoliteFetcher("test-agent", TimeSpan.Zero, WebStub.Dns(), web, clock));
            if (log is not null) s.AddSingleton(log);
        }, logLevel, "Development", settings);

    private static StringContent Json(object body) => new(JsonSerializer.Serialize(body), Encoding.UTF8, "application/json");

    private static async Task<JsonNode> Read(HttpClient client, string pageId, CancellationToken ct) =>
        await Wait.UntilAsync(async () => JsonNode.Parse(await client.GetStringAsync($"/v1/documents/{pageId}", ct))!,
            d => (string?)d["document"]!["status"] != "PENDING", "the page to be read", ct);

    [Fact]
    public async Task A_url_is_fetched_by_a_job_here_and_read_as_the_one_application_reads_it_and_only_page_and_job_rows_are_kept()
    {
        var ct = TestContext.Current.CancellationToken;
        var clock = new ManualTimeProvider(T0);
        var reader = new Model(StageReaderNames.Classifier, LegalStage.Indicted);
        await using var platform = Platform(Web(Article()), clock, reader);
        using var client = platform.CreateClient();

        using var posted = await client.PostAsync("/v1/documents", Json(new { url = "https://News.Example.test/case/7?utm_source=feed#top" }), ct);

        const string canonical = "https://news.example.test/case/7";
        var pageId = PageUrl.PageId(canonical);
        Assert.Equal((HttpStatusCode.Accepted, $"/v1/documents/{pageId}"), (posted.StatusCode, posted.Headers.Location!.ToString()));
        var expectedQueued = $$$"""{"schemaVersion":1,"document":{"pageId":"{{{pageId}}}","url":"{{{canonical}}}","status":"PENDING","requestedAt":"2026-12-05T00:00:00+00:00"}}""";
        Assert.True(JsonNode.DeepEquals(JsonNode.Parse(expectedQueued), JsonNode.Parse(await posted.Content.ReadAsStringAsync(ct))), await posted.Content.ReadAsStringAsync(ct));

        var read = await Read(client, pageId, ct);
        // Only the whole SHA-256 names the page: its first 16 digits, the earlier form, are 404.
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync($"/v1/documents/{pageId[..16]}", ct)).StatusCode);

        // The one-application PageService on its own database, with the same page, reader and clock.
        using var oneApplicationDb = new TestDatabase();
        var oneApplication = new PageService(new PageStore(oneApplicationDb.Db),
            (u, c) => WebPages.ReadAsync(new PoliteFetcher("test-agent", TimeSpan.Zero, WebStub.Dns(), Web(Article()), clock), u, c), clock, stageReaders: [reader]);
        await oneApplication.SubmitAsync(canonical, ct);
        await new BatchService(new JobStore(oneApplicationDb.Db), null, null, new BatchOptions(), clock, pages: oneApplication).RunOnceAsync(ct);
        var stored = (await oneApplication.GetAsync(pageId, ct))! with { JobId = null, BatchId = null };
        Assert.Equal(PageStatus.Read, stored.Status);
        Assert.True(JsonNode.DeepEquals(JsonSerializer.SerializeToNode(stored, CaseJson.Options), read["document"]), read.ToJsonString());
        Assert.Equal(1, (int)read["schemaVersion"]!);

        // Fetched within a day: 200 with the page as stored; a day later it is fetched again.
        using var again = await client.PostAsync("/v1/documents", Json(new { url = canonical }), ct);
        Assert.Equal(HttpStatusCode.OK, again.StatusCode);
        Assert.True(JsonNode.DeepEquals(read, JsonNode.Parse(await again.Content.ReadAsStringAsync(ct))));
        // The job is marked done after the page is stored: the clock moves only once it is, so no lease runs out under it.
        await using var db = new SqliteConnection(platform.ConnectionString);
        await Wait.UntilAsync(() => db.ExecuteScalarAsync<long>("SELECT COUNT(*) FROM job WHERE job_type = 'FETCH_PAGE' AND status = 'SUCCEEDED'"),
            n => n == 1, "the first page job to complete", ct);
        clock.Advance(PageService.MaxAge);
        using var later = await client.PostAsync("/v1/documents", Json(new { url = canonical }), ct);
        Assert.Equal(HttpStatusCode.Accepted, later.StatusCode);
        await Read(client, pageId, ct);

        // The platform's database: rows in its page and job tables only (and the schema's own journal).
        // The page is stored before its job is marked done: the jobs are waited for, not read at once.
        await Wait.UntilAsync(() => db.ExecuteScalarAsync<long>("SELECT COUNT(*) FROM job WHERE job_type = 'FETCH_PAGE' AND status = 'SUCCEEDED'"),
            n => n == 2, "both page jobs to complete", ct);
        var tables = await db.QueryAsync<string>("SELECT name FROM sqlite_master WHERE type = 'table' AND name NOT LIKE 'sqlite_%'");
        var written = new List<string>();
        foreach (var table in tables)
            if (await db.ExecuteScalarAsync<long>($"SELECT COUNT(*) FROM \"{table}\"") > 0) written.Add(table);
        Assert.Equal(["job", "schemaversions", "web_page"], written.Select(t => t.ToLowerInvariant()).Order(StringComparer.Ordinal));
        Assert.Equal(2, await db.ExecuteScalarAsync<long>("SELECT COUNT(*) FROM job"));
        SqliteConnection.ClearPool(db);
    }

    [Theory]
    [InlineData("""{"url":"https://user:secret@news.example.test/a"}""", "a user name or password in the URL")]
    [InlineData("""{"url":"https://news.example.test:8443/a"}""", "a port other than 80 or 443")]
    [InlineData("""{"url":"file:///etc/passwd"}""", "not http or https")]
    [InlineData("""{"url":"/relative/path"}""", "not an absolute URL")]
    [InlineData("""{}""", "no URL")]
    [InlineData("""null""", "no URL")]
    public async Task A_url_that_cannot_be_fetched_is_an_invalid_request_naming_the_rule(string body, string rule)
    {
        var ct = TestContext.Current.CancellationToken;
        var web = Web(Article());
        await using var platform = Platform(web, new ManualTimeProvider(T0), new Model(StageReaderNames.Classifier, LegalStage.Indicted));
        using var client = platform.CreateClient();

        using var answer = await client.PostAsync("/v1/documents", new StringContent(body, Encoding.UTF8, "application/json"), ct);

        Assert.Equal(HttpStatusCode.BadRequest, answer.StatusCode);
        var problem = JsonNode.Parse(await answer.Content.ReadAsStringAsync(ct))!;
        Assert.Equal(("/api/codes/INVALID_REQUEST", $"The URL cannot be fetched: {rule}.", "url", rule),
            ((string?)problem["type"], (string?)problem["detail"], (string?)problem["errors"]![0]!["parameter"], (string?)problem["errors"]![0]!["rule"]));
        Assert.DoesNotContain("secret", problem.ToJsonString(), StringComparison.Ordinal);
        Assert.Empty(web.Requested);
    }

    [Theory]
    [InlineData("0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef")] // the shape of a page id, no page
    [InlineData("0123456789ABCDEF0123456789ABCDEF0123456789ABCDEF0123456789ABCDEF")]
    [InlineData("0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcde")]
    [InlineData("0123456789abcdef")] // the earlier 16-digit form
    [InlineData("QZMARK7-chang-wen-hua")]
    public async Task A_page_id_of_another_shape_or_no_page_is_404_with_the_route_template_only(string pageId)
    {
        var ct = TestContext.Current.CancellationToken;
        await using var platform = Platform(Web(Article()), new ManualTimeProvider(T0), new Model(StageReaderNames.Classifier, LegalStage.Indicted));
        using var client = platform.CreateClient();

        using var answer = await client.GetAsync($"/v1/documents/{pageId}", ct);

        Assert.Equal(HttpStatusCode.NotFound, answer.StatusCode);
        var problem = JsonNode.Parse(await answer.Content.ReadAsStringAsync(ct))!;
        Assert.Equal(("/api/codes/NOT_FOUND", "GET", "/v1/documents/{pageId}"),
            ((string?)problem["type"], (string?)problem["errors"]![0]!["method"], (string?)problem["errors"]![0]!["route"]));
        Assert.DoesNotContain(pageId, problem.ToJsonString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Nothing_of_a_url_or_a_page_is_logged()
    {
        var ct = TestContext.Current.CancellationToken;
        var log = new PlatformApiTests.EveryLog();
        // A model that answers nothing, so the page's reading logs its missing answer; one attempt, which stores the page.
        await using var platform = Platform(Web(Article("QZTEXT9")), new ManualTimeProvider(T0), new Model(StageReaderNames.LanguageModel, null), "Trace", log,
            ("Batch:MaxAttempts", "1"));
        using var client = platform.CreateClient();

        using var posted = await client.PostAsync("/v1/documents", Json(new { url = "https://news.example.test/QZPATH9/story?id=QZQUERY9" }), ct);
        var pageId = (string)JsonNode.Parse(await posted.Content.ReadAsStringAsync(ct))!["document"]!["pageId"]!;
        var read = await Read(client, pageId, ct);
        using var refused = await client.PostAsync("/v1/documents", Json(new { url = "https://QZHOST9.example.test:8443/QZPATH9" }), ct);

        Assert.Equal(("READ", HttpStatusCode.BadRequest), ((string?)read["document"]!["status"], refused.StatusCode));
        Assert.Contains(log.Entries, e => e.Contains("gave no answer", StringComparison.Ordinal));
        // A host name may be logged (none is today); a URL's path or query, the page's text and its names may not.
        string[] markers = ["QZPATH9", "QZQUERY9", "QZTEXT9", "張文華", "李小華"];
        Assert.DoesNotContain(log.Entries, e => markers.Any(m => e.Contains(m, StringComparison.Ordinal)));
        var refusal = await refused.Content.ReadAsStringAsync(ct);
        Assert.DoesNotContain(markers.Append("QZHOST9"), m => refusal.Contains(m, StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("/v1/documents")]
    [InlineData("/v1/readings")]
    public async Task A_body_over_the_limit_is_a_413_problem_and_no_server_error_is_logged(string path)
    {
        var ct = TestContext.Current.CancellationToken;
        var log = new PlatformApiTests.EveryLog();
        // The body limit is Kestrel's: a real server on a dynamic port (RequestLimitTests).
        await using var platform = Platform(Web(Article()), new ManualTimeProvider(T0), new Model(StageReaderNames.Classifier, LegalStage.Indicted), "Information", log,
            ("Api:MaxRequestBytes", "1024"), ("urls", "http://127.0.0.1:0"));
        platform.UseKestrel();
        platform.StartServer();
        using var client = platform.CreateClient();

        using var answer = await client.PostAsync(path, Json(new { url = "https://news.example.test/" + new string('a', 2048) }), ct);

        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, answer.StatusCode);
        var problem = JsonNode.Parse(await answer.Content.ReadAsStringAsync(ct))!;
        // The exception handler answers after the endpoint is left: no route, and never the path.
        Assert.Equal(("/api/codes/HTTP_ERROR", "POST", (string?)null), ((string?)problem["type"], (string?)problem["errors"]![0]!["method"], (string?)problem["errors"]![0]!["route"]));
        Assert.DoesNotContain(path, problem.ToJsonString(), StringComparison.Ordinal);
        Assert.DoesNotContain(log.Entries, e => e.StartsWith("Error", StringComparison.Ordinal) || e.StartsWith("Critical", StringComparison.Ordinal));
        Assert.DoesNotContain(log.Entries, e => e.Contains("BadHttpRequestException", StringComparison.Ordinal));
    }
}

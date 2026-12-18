using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Aml.Core.PublicTextReading.Pages;
using Aml.Core.PublicTextReading.Stages;
using Aml.Infra.PublicTextReading.Persistence;
using Aml.Infra.PublicTextReading.Web;
using Aml.Infra.PublicTextReading.Web.Fetch;
using Aml.Services.Jobs;
using Aml.Services.Ports;
using Aml.Services.PublicTextReading.Pages;
using Dapper;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Aml.Tests.E2E.PublicTextReading;

/// <summary>
/// readUrls, getDocument and getDocuments on the platform's host (platform-contract.md): a URL queued, fetched by the
/// platform's own FETCH_PAGE job and read as the one-application page side reads it; a kept page read answered at once
/// whatever its age; the URL rules per entry; only a page id's shape looked up; the platform's database holding page
/// and job rows only; nothing of a URL or a page in its logs.
/// </summary>
[EndToEnd(typeof(PageReceiver))]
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
        Action<IServiceCollection>? services = null, params (string, string)[] settings) =>
        new(s =>
        {
            s.AddSingleton(clock).AddSingleton(reader).AddSingleton(new PoliteFetcher("test-agent", TimeSpan.Zero, WebStub.Dns(), web, clock));
            if (log is not null) s.AddSingleton(log);
            services?.Invoke(s);
        }, logLevel, "Development", settings);

    /// <summary>The platform's page store, its receipt reads (a waiting read's polls) counted with the cancellation each was
    /// given, and failing once told to.</summary>
    private sealed class ObservedStore : IPageStore
    {
        private int _polls;
        public PageStore Inner { get; set; } = null!;
        public int Polls => Volatile.Read(ref _polls);
        public CancellationToken LastPoll { get; private set; }
        public bool Fail { get; set; }

        public Task<IReadOnlyList<PageReceipt>> GetReceiptsAsync(IReadOnlyList<PageId> pageIds, CancellationToken ct)
        {
            LastPoll = ct;
            Interlocked.Increment(ref _polls);
            return Fail ? throw new InvalidOperationException("The store failed.") : Inner.GetReceiptsAsync(pageIds, ct);
        }

        public Task<PageUnderJob?> GetAsync(PageId pageId, CancellationToken ct) => Inner.GetAsync(pageId, ct);
        public Task<IReadOnlyList<PageUnderJob>> GetAllAsync(IReadOnlyList<PageId> pageIds, CancellationToken ct) => Inner.GetAllAsync(pageIds, ct);
        public Task<IReadOnlyList<StoredPage>> SubmittedAsync(IReadOnlyList<PageId> pageIds, bool transient, DateTimeOffset before, CancellationToken ct) =>
            Inner.SubmittedAsync(pageIds, transient, before, ct);
        public Task<IReadOnlyList<PageReceipt>> QueueAsync(IReadOnlyList<(PageReceipt Page, NewJob Job)> pages, bool transient, CancellationToken ct) => Inner.QueueAsync(pages, transient, ct);
        public Task<bool> SaveAsync(PageUnderJob stored, CancellationToken ct) => Inner.SaveAsync(stored, ct);
        public Task<int> QueueStrandedAsync(DateTimeOffset before, Func<PageReceipt, NewJob> job, CancellationToken ct) => Inner.QueueStrandedAsync(before, job, ct);
        public Task ReleaseAsync(IReadOnlyList<PageId> pageIds, DateTimeOffset before, CancellationToken ct) => Inner.ReleaseAsync(pageIds, before, ct);
    }

    private const string Fast = "https://news.example.test/case/1", Slow = "https://slow.example.test/case/2";
    private static readonly string FastId = PageId.Of(Fast).ToString(), SlowId = PageId.Of(Slow).ToString();

    /// <summary>A platform on the manual clock where both URLs were received: the fast page read, the slow page's fetch held
    /// until <paramref name="fetching"/> is set (by the test, in a finally; the test's cancellation ends the hold too, so a
    /// failed test does not leave the fetch blocked); its store observed.</summary>
    private static async Task<(PlatformHost Platform, HttpClient Client, ObservedStore Store)> HeldAsync(ManualResetEventSlim fetching, ManualTimeProvider clock, CancellationToken ct)
    {
        var web = new WebStub(u =>
        {
            if (u.AbsolutePath == "/robots.txt") return (HttpStatusCode.NotFound, "text/plain", []);
            if (u.Host == "slow.example.test") fetching.Wait(ct);
            return (HttpStatusCode.OK, "text/html", Encoding.UTF8.GetBytes(Article()));
        });
        var store = new ObservedStore();
        var platform = Platform(web, clock, new Model(StageReaderNames.Classifier, LegalStage.Indicted),
            services: s => s.AddSingleton<IPageStore>(sp =>
            {
                store.Inner = new PageStore(sp.GetRequiredService<Aml.Infra.Persistence.SqliteDatabase>());
                return store;
            }));
        var client = platform.CreateClient();
        using (await client.PostAsync("/v1/documents", Urls(Fast, Slow), ct)) { }
        await Read(client, FastId, ct);
        return (platform, client, store);
    }

    /// <summary>getDocuments for the fast and the slow page with a wait, answered as a stream not yet read.</summary>
    private static async Task<HttpResponseMessage> LookupAsync(HttpClient client, int waitSeconds, CancellationToken ct)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, "/v1/documents/lookup") { Content = Json(new { pageIds = new[] { FastId, SlowId }, waitSeconds }) };
        return await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct);
    }

    /// <summary>One step of the platform's clock, a poll's second, once the platform is seen waiting on it: a timer due within
    /// the second (the reading's poll, or a heartbeat). Returns false, moving nothing, once <paramref name="done"/> holds. The
    /// clock never moves on real time; the only real-time bound is Wait.UntilAsync's, which turns a platform that never waits
    /// into a failure, since TestServer offers nothing else to observe that it is idle.</summary>
    private static async Task<bool> StepAsync(ManualTimeProvider clock, Func<bool> done, CancellationToken ct)
    {
        await Wait.UntilAsync(() => Task.FromResult(done() || clock.FiresWithin(PageReceiver.SettlePoll)), ready => ready, "the platform to wait on its clock", ct);
        if (done()) return false;
        clock.Advance(PageReceiver.SettlePoll);
        return true;
    }

    /// <summary>The next line of a streamed answer (null: it ended), the platform's clock stepped until it comes.</summary>
    private static async Task<JsonNode?> NextLineAsync(StreamReader reader, ManualTimeProvider clock, CancellationToken ct)
    {
        var line = reader.ReadLineAsync(ct).AsTask();
        while (await StepAsync(clock, () => line.IsCompleted, ct)) { }
        return await line is { } text ? JsonNode.Parse(text) : null;
    }

    private static StringContent Json(object body) => new(JsonSerializer.Serialize(body), Encoding.UTF8, "application/json");

    private static StringContent Urls(params string[] urls) => Json(new { urls });

    /// <summary>The lines of a getDocuments answer, each parsed.</summary>
    private static async Task<List<JsonNode>> Lines(HttpResponseMessage answer, CancellationToken ct) =>
        [.. (await answer.Content.ReadAsStringAsync(ct)).Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(l => JsonNode.Parse(l)!)];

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

        using var posted = await client.PostAsync("/v1/documents", Urls("https://News.Example.test/case/7?utm_source=feed#top"), ct);

        const string canonical = "https://news.example.test/case/7";
        var pageId = PageId.Of(canonical).ToString();
        Assert.Equal(HttpStatusCode.OK, posted.StatusCode);
        var expectedQueued = $$$"""{"schemaVersion":2,"pages":[{"receipt":{"pageId":"{{{pageId}}}","url":"{{{canonical}}}","status":"PENDING","requestedAt":"2026-12-05T00:00:00+00:00"}}]}""";
        Assert.True(JsonNode.DeepEquals(JsonNode.Parse(expectedQueued), JsonNode.Parse(await posted.Content.ReadAsStringAsync(ct))), await posted.Content.ReadAsStringAsync(ct));

        var read = await Read(client, pageId, ct);
        // Only the whole SHA-256 names the page: its first 16 digits are 404.
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync($"/v1/documents/{pageId[..16]}", ct)).StatusCode);

        // The one-application page side on its own database, with the same page, reader and clock.
        using var oneApplicationDb = new TestDatabase();
        var oneApplication = new LocalPages(new PageStore(oneApplicationDb.Db),
            (u, c) => WebPages.ReadAsync(new PoliteFetcher("test-agent", TimeSpan.Zero, WebStub.Dns(), Web(Article()), clock), u, c), clock, stageReaders: [reader]);
        await oneApplication.SubmitOneAsync(canonical, transient: false, ct);
        await new JobDispatcher(JobStoreExtensions.Jobs(oneApplicationDb.Db), new BatchOptions(), clock, oneApplication.Fetcher).RunOnceAsync(ct);
        var stored = (await oneApplication.GetAsync(PageId.Parse(pageId), ct))!;
        Assert.Equal(PageStatus.Read, stored.Status);
        Assert.True(JsonNode.DeepEquals(JsonSerializer.SerializeToNode(stored, AmlJson.Options), read["document"]), read.ToJsonString());
        Assert.Equal(2, (int)read["schemaVersion"]!);

        // The page asked again, at once and 400 days later: 200 with its receipt as stored (kept and READ, nothing of its text
        // or reading), never fetched again.
        var readReceipt = JsonNode.Parse($$$"""{"pageId":"{{{pageId}}}","url":"{{{canonical}}}","status":"READ","requestedAt":"2026-12-05T00:00:00+00:00","fetchedAt":{{{read["document"]!["fetchedAt"]!.ToJsonString()}}}}""");
        using var again = await client.PostAsync("/v1/documents", Urls(canonical), ct);
        var againBody = await again.Content.ReadAsStringAsync(ct);
        Assert.True(JsonNode.DeepEquals(readReceipt, JsonNode.Parse(againBody)!["pages"]![0]!["receipt"]), againBody);
        // The job is marked done after the page is stored: the clock moves only once it is, so no lease runs out under it.
        await using var db = new SqliteConnection(platform.ConnectionString);
        await Wait.UntilAsync(() => db.ExecuteScalarAsync<long>("SELECT COUNT(*) FROM job WHERE job_type = 'FETCH_PAGE' AND status = 'SUCCEEDED'"),
            n => n == 1, "the page job to complete", ct);
        clock.Advance(TimeSpan.FromDays(400));
        using var later = await client.PostAsync("/v1/documents", Urls(canonical), ct);
        Assert.True(JsonNode.DeepEquals(readReceipt, JsonNode.Parse(await later.Content.ReadAsStringAsync(ct))!["pages"]![0]!["receipt"]));

        // getDocuments: the pages by their ids in one request, null for an id no page has and for one of another shape (answered
        // first, as asked), the rest a line each in the request's order, then the last line with none pending.
        using var looked = await client.PostAsync("/v1/documents/lookup", Json(new { pageIds = new[] { new string('0', 64), pageId, "QZMARK7" } }), ct);
        var lines = await Lines(looked, ct);
        Assert.Equal((HttpStatusCode.OK, "application/x-ndjson"), (looked.StatusCode, looked.Content.Headers.ContentType?.MediaType));
        Assert.True(JsonNode.DeepEquals(JsonNode.Parse($$"""
            [{"schemaVersion":2,"pageId":"QZMARK7","document":null},
             {"schemaVersion":2,"pageId":"{{new string('0', 64)}}","document":null},
             {"schemaVersion":2,"pageId":"{{pageId}}","document":{{read["document"]!.ToJsonString()}}},
             {"schemaVersion":2,"complete":true,"pending":[]}]
            """), new JsonArray([.. lines])), string.Join('\n', lines.Select(l => l.ToJsonString())));

        // The platform's database: rows in its page and job tables only (and the schema's own journal), one job.
        var tables = await db.QueryAsync<string>("SELECT name FROM sqlite_master WHERE type = 'table' AND name NOT LIKE 'sqlite_%'");
        var written = new List<string>();
        foreach (var table in tables)
            if (await db.ExecuteScalarAsync<long>($"SELECT COUNT(*) FROM \"{table}\"") > 0) written.Add(table);
        Assert.Equal(["job", "schemaversions", "web_page"], written.Select(t => t.ToLowerInvariant()).Order(StringComparer.Ordinal));
        Assert.Equal(1, await db.ExecuteScalarAsync<long>("SELECT COUNT(*) FROM job"));
        SqliteConnection.ClearPool(db);
    }

    // releaseDocument (platform-contract.md): 204 whatever is there; only a page submitted transient is removed, a kept page
    // (a received URL) is still served, and an unknown or ill-shaped id is no error.
    [Theory]
    [InlineData(true, true, HttpStatusCode.NotFound)]
    [InlineData(false, true, HttpStatusCode.OK)]
    [InlineData(false, false, HttpStatusCode.NotFound)]
    public async Task Release_answers_204_and_removes_only_a_transient_page(bool transient, bool submitted, HttpStatusCode after)
    {
        var ct = TestContext.Current.CancellationToken;
        await using var platform = Platform(Web(Article()), new ManualTimeProvider(T0), new Model(StageReaderNames.Classifier, LegalStage.Indicted));
        using var client = platform.CreateClient();
        const string url = "https://news.example.test/case/8";
        var pageId = PageId.Of(url).ToString();
        if (submitted)
        {
            using var posted = await client.PostAsync("/v1/documents", new StringContent($$"""{"urls":["{{url}}"],"transient":{{(transient ? "true" : "false")}}}""", Encoding.UTF8, "application/json"), ct);
            await Read(client, pageId, ct);
        }

        using var released = await client.DeleteAsync($"/v1/documents/{pageId}", ct);
        using var odd = await client.DeleteAsync("/v1/documents/QZMARK7-chang-wen-hua", ct);

        Assert.Equal((HttpStatusCode.NoContent, "", HttpStatusCode.NoContent), (released.StatusCode, await released.Content.ReadAsStringAsync(ct), odd.StatusCode));
        Assert.Equal(after, (await client.GetAsync($"/v1/documents/{pageId}", ct)).StatusCode);
    }

    // A URL that cannot be fetched is its own entry naming the rule, never the URL, and nothing is fetched for it.
    [Fact]
    public async Task A_url_that_cannot_be_fetched_is_an_entry_naming_the_rule()
    {
        var ct = TestContext.Current.CancellationToken;
        var web = Web(Article());
        await using var platform = Platform(web, new ManualTimeProvider(T0), new Model(StageReaderNames.Classifier, LegalStage.Indicted));
        using var client = platform.CreateClient();

        using var answer = await client.PostAsync("/v1/documents", new StringContent("""{"urls":["https://user:secret@news.example.test/a",null]}""", Encoding.UTF8, "application/json"), ct);

        Assert.Equal(HttpStatusCode.OK, answer.StatusCode);
        var body = await answer.Content.ReadAsStringAsync(ct);
        Assert.True(JsonNode.DeepEquals(JsonNode.Parse("""{"schemaVersion":2,"pages":[{"rule":"a user name or password in the URL"},{"rule":"no URL"}]}"""), JsonNode.Parse(body)), body);
        Assert.Empty(web.Requested);
    }

    // A request is refused whole for its list alone: absent, empty or over its cap (500 URLs, 500 page ids), and getDocuments
    // for a waitSeconds out of 0 to 300.
    [Theory]
    [InlineData("/v1/documents", "null", "urls", "MISSING")]
    [InlineData("/v1/documents", """{"transient":true}""", "urls", "MISSING")]
    [InlineData("/v1/documents", """{"urls":[]}""", "urls", "MISSING")]
    [InlineData("/v1/documents", "501", "urls", "COUNT")]
    [InlineData("/v1/documents", """{"urls":""", "body", "MALFORMED")]
    [InlineData("/v1/documents/lookup", """{"pageIds":[]}""", "pageIds", "MISSING")]
    [InlineData("/v1/documents/lookup", "501", "pageIds", "COUNT")]
    [InlineData("/v1/documents/lookup", """{"pageIds":["a"],"waitSeconds":-1}""", "waitSeconds", "RANGE")]
    [InlineData("/v1/documents/lookup", """{"pageIds":["a"],"waitSeconds":301}""", "waitSeconds", "RANGE")]
    public async Task A_request_without_its_list_or_over_its_cap_is_refused_whole(string path, string body, string parameter, string problem)
    {
        var ct = TestContext.Current.CancellationToken;
        var web = Web(Article());
        await using var platform = Platform(web, new ManualTimeProvider(T0), new Model(StageReaderNames.Classifier, LegalStage.Indicted));
        using var client = platform.CreateClient();
        if (int.TryParse(body, System.Globalization.CultureInfo.InvariantCulture, out var count))
            body = JsonSerializer.Serialize(new Dictionary<string, string[]> { [parameter] = [.. Enumerable.Range(1, count).Select(i => $"https://news.example.test/{i}")] });

        using var answer = await client.PostAsync(path, new StringContent(body, Encoding.UTF8, "application/json"), ct);

        var refusal = JsonNode.Parse(await answer.Content.ReadAsStringAsync(ct))!;
        Assert.Equal((HttpStatusCode.BadRequest, "/api/codes/INVALID_REQUEST", parameter, problem),
            (answer.StatusCode, (string?)refusal["type"], (string?)refusal["errors"]![0]!["parameter"], (string?)refusal["errors"]![0]!["problem"]));
        await using var db = new SqliteConnection(platform.ConnectionString);
        Assert.Equal((0, 0L), (web.Requested.Count, await db.ExecuteScalarAsync<long>("SELECT COUNT(*) FROM job")));
        SqliteConnection.ClearPool(db);
    }

    // The store failing while the answer waits: the status was sent with the first line, so the stream just ends, without
    // its last line.
    [Fact]
    public async Task A_store_failure_mid_stream_ends_the_answer_without_its_last_line()
    {
        var ct = TestContext.Current.CancellationToken;
        using var fetching = new ManualResetEventSlim();
        var clock = new ManualTimeProvider(T0);
        var (platform, client, store) = await HeldAsync(fetching, clock, ct);
        await using (platform)
        using (client)
        {
            try
            {
                using var answer = await LookupAsync(client, 30, ct);
                using var reader = new StreamReader(await answer.Content.ReadAsStreamAsync(ct));
                Assert.Equal(FastId, (string?)(await NextLineAsync(reader, clock, ct))!["pageId"]);
                store.Fail = true;

                var rest = new List<JsonNode>();
                try
                {
                    while (await NextLineAsync(reader, clock, ct) is { } line) rest.Add(line);
                }
                catch (Exception e) when (e is IOException or HttpRequestException)
                {
                    // the stream cut: its end, as a reader on a real connection sees it
                }

                Assert.True(store.Polls > 0);
                Assert.All(rest, l => Assert.Null(l["complete"]));
            }
            finally
            {
                fetching.Set();
            }
        }
    }

    [Theory]
    [InlineData("0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef")] // the shape of a page id, no page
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
        var log = new EveryLog();
        // A model that answers nothing, so the page's reading logs its missing answer; one attempt, which stores the page.
        await using var platform = Platform(Web(Article("QZTEXT9")), new ManualTimeProvider(T0), new Model(StageReaderNames.LanguageModel, null), "Trace", log, null,
            ("Batch:MaxAttempts", "1"));
        using var client = platform.CreateClient();

        using var posted = await client.PostAsync("/v1/documents", Urls("https://news.example.test/QZPATH9/story?id=QZQUERY9"), ct);
        var pageId = (string)JsonNode.Parse(await posted.Content.ReadAsStringAsync(ct))!["pages"]![0]!["receipt"]!["pageId"]!;
        var read = await Read(client, pageId, ct);
        using var refused = await client.PostAsync("/v1/documents", Urls("https://QZHOST9.example.test:8443/QZPATH9"), ct);

        Assert.Equal(("READ", "a port other than 80 or 443"), ((string?)read["document"]!["status"], (string?)JsonNode.Parse(await refused.Content.ReadAsStringAsync(ct))!["pages"]![0]!["rule"]));
        Assert.Contains(log.Entries, e => e.Contains("gave no answer", StringComparison.Ordinal));
        // A host name may be logged (none is today); a URL's path or query, the page's text and its names may not.
        string[] markers = ["QZPATH9", "QZQUERY9", "QZTEXT9", "張文華", "李小華"];
        Assert.DoesNotContain(log.Entries, e => markers.Any(m => e.Contains(m, StringComparison.Ordinal)));
        var refusal = await refused.Content.ReadAsStringAsync(ct);
        Assert.DoesNotContain(markers.Append("QZHOST9"), m => refusal.Contains(m, StringComparison.Ordinal));
    }
}

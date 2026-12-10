using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Aml.Core.Cases;
using Aml.Core.Pages;
using Aml.Services.Ports;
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

namespace Aml.Tests.E2E.Platform;

/// <summary>
/// readUrls, getDocument and getDocuments on the platform's host (platform-contract.md): a URL queued, fetched by the platform's
/// own FETCH_PAGE job and read as the one-application page side reads it; a kept page read answered at once whatever its age;
/// the URL rules per entry and the lists' caps; only a page id's shape looked up; the platform's database holding page and job
/// rows only; nothing of a URL or a page in its logs; a body over the limit answered without a server error.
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

        public Task<IReadOnlyList<PageReceipt>> GetReceiptsAsync(IReadOnlyList<string> pageIds, CancellationToken ct)
        {
            LastPoll = ct;
            Interlocked.Increment(ref _polls);
            return Fail ? throw new InvalidOperationException("The store failed.") : Inner.GetReceiptsAsync(pageIds, ct);
        }

        public Task<PageRecord?> GetAsync(string pageId, CancellationToken ct) => Inner.GetAsync(pageId, ct);
        public Task<IReadOnlyList<PageRecord>> GetAllAsync(IReadOnlyList<string> pageIds, CancellationToken ct) => Inner.GetAllAsync(pageIds, ct);
        public Task<IReadOnlyList<StoredPage>> SubmittedAsync(IReadOnlyList<string> pageIds, bool transient, DateTimeOffset before, CancellationToken ct) =>
            Inner.SubmittedAsync(pageIds, transient, before, ct);
        public Task<IReadOnlyList<PageReceipt>> QueueAsync(IReadOnlyList<(PageReceipt Page, NewJob Job)> pages, bool transient, CancellationToken ct) => Inner.QueueAsync(pages, transient, ct);
        public Task<bool> SaveAsync(PageRecord page, CancellationToken ct) => Inner.SaveAsync(page, ct);
        public Task<int> QueueStrandedAsync(DateTimeOffset before, Func<PageReceipt, NewJob> job, CancellationToken ct) => Inner.QueueStrandedAsync(before, job, ct);
        public Task ReleaseAsync(IReadOnlyList<string> pageIds, DateTimeOffset before, CancellationToken ct) => Inner.ReleaseAsync(pageIds, before, ct);
    }

    private const string Fast = "https://news.example.test/case/1", Slow = "https://slow.example.test/case/2";
    private static readonly string FastId = PageUrl.PageId(Fast), SlowId = PageUrl.PageId(Slow);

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

    /// <summary>The lines of a streamed answer up to its last line, read as the clock moves.</summary>
    private static async Task<List<JsonNode>> LinesToTheEndAsync(StreamReader reader, ManualTimeProvider clock, CancellationToken ct)
    {
        var lines = new List<JsonNode>();
        while (await NextLineAsync(reader, clock, ct) is { } line)
        {
            lines.Add(line);
            if (line["complete"] is not null) break;
        }
        return lines;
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
        var pageId = PageUrl.PageId(canonical);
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
        await new BatchService(new JobStore(oneApplicationDb.Db), null, new BatchOptions(), clock, pages: oneApplication.Fetcher).RunOnceAsync(ct);
        var stored = (await oneApplication.GetAsync(pageId, ct))! with { JobId = null, BatchId = null };
        Assert.Equal(PageStatus.Read, stored.Status);
        Assert.True(JsonNode.DeepEquals(JsonSerializer.SerializeToNode(stored, CaseJson.Options), read["document"]), read.ToJsonString());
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

        // getDocuments: the pages by their ids in one request, a line each in the request's order, null for an id no page has and
        // for one of another shape, then the last line with none pending.
        using var looked = await client.PostAsync("/v1/documents/lookup", Json(new { pageIds = new[] { new string('0', 64), pageId, "QZMARK7" } }), ct);
        var lines = await Lines(looked, ct);
        Assert.Equal((HttpStatusCode.OK, "application/x-ndjson"), (looked.StatusCode, looked.Content.Headers.ContentType?.MediaType));
        Assert.True(JsonNode.DeepEquals(JsonNode.Parse($$"""
            [{"schemaVersion":2,"pageId":"{{new string('0', 64)}}","document":null},
             {"schemaVersion":2,"pageId":"{{pageId}}","document":{{read["document"]!.ToJsonString()}}},
             {"schemaVersion":2,"pageId":"QZMARK7","document":null},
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
        var pageId = PageUrl.PageId(url);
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

    // getDocuments takes 1 to 500 page ids and a wait of 0 to 300 s (absent: 0): ids no page has are answered at once, a line
    // each, and the last line names none pending, whatever the wait.
    [Theory]
    [InlineData(1, null)]
    [InlineData(500, 0)]
    [InlineData(1, 300)]
    public async Task GetDocuments_takes_up_to_500_ids_and_a_wait_up_to_300_seconds(int count, int? waitSeconds)
    {
        var ct = TestContext.Current.CancellationToken;
        await using var platform = Platform(Web(Article()), new ManualTimeProvider(T0), new Model(StageReaderNames.Classifier, LegalStage.Indicted));
        using var client = platform.CreateClient();
        string[] ids = [.. Enumerable.Range(1, count).Select(i => i.ToString("x64", System.Globalization.CultureInfo.InvariantCulture))];

        using var answer = await client.PostAsync("/v1/documents/lookup", Json(new { pageIds = ids, waitSeconds }), ct);

        var lines = await Lines(answer, ct);
        Assert.Equal(HttpStatusCode.OK, answer.StatusCode);
        Assert.Equal(ids, lines.SkipLast(1).Select(l => (string)l["pageId"]!));
        Assert.All(lines.SkipLast(1), l => Assert.Null(l["document"]));
        Assert.True(JsonNode.DeepEquals(JsonNode.Parse("""{"schemaVersion":2,"complete":true,"pending":[]}"""), lines[^1]));
    }

    // The fetches are jobs queued by readUrls, never tied to a getDocuments answer: a caller that goes away mid-stream, while
    // the answer waits for a page still fetching, cancels the platform's reading (its polls see the request's cancellation:
    // RequestAborted fired), leaves every fetch to finish, and asking again answers every page at once. What TestServer does
    // not show: a real TCP disconnect, Kestrel's own flushing and abort detection, and what a proxy in between does with the
    // stream; those are seen only against a real host.
    [Fact]
    public async Task A_caller_gone_mid_stream_leaves_every_fetch_to_finish_and_asking_again_answers_all_at_once()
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
                using (var answer = await LookupAsync(client, 300, ct))
                {
                    using var reader = new StreamReader(await answer.Content.ReadAsStreamAsync(ct));
                    Assert.Equal(FastId, (string?)(await NextLineAsync(reader, clock, ct))!["pageId"]);
                    while (await StepAsync(clock, () => store.Polls > 0, ct)) { }
                    Assert.False(store.LastPoll.IsCancellationRequested);
                } // gone: the answer disposed while it waits for the slow page
                await Wait.UntilAsync(() => Task.FromResult(store.LastPoll.IsCancellationRequested), cancelled => cancelled, "the reading to be cancelled", ct);
            }
            finally
            {
                fetching.Set();
            }
            await Read(client, SlowId, ct);

            using var again = await client.PostAsync("/v1/documents/lookup", Json(new { pageIds = new[] { FastId, SlowId } }), ct);
            var lines = await Lines(again, ct);
            Assert.Equal([(FastId, "READ"), (SlowId, "READ")], lines.SkipLast(1).Select(l => ((string)l["pageId"]!, (string)l["document"]!["status"]!)));
            Assert.True(JsonNode.DeepEquals(JsonNode.Parse("""{"schemaVersion":2,"complete":true,"pending":[]}"""), lines[^1]));
        }
    }

    // The wait passing with the slow page still fetching: the status at once, the fast page, a heartbeat every 10 s naming the
    // slow page, and at the wait's end (30 s on the platform's clock, not before) the last line naming it pending.
    [Fact]
    public async Task The_wait_passing_ends_the_answer_with_the_page_still_fetching_pending()
    {
        var ct = TestContext.Current.CancellationToken;
        using var fetching = new ManualResetEventSlim();
        var clock = new ManualTimeProvider(T0);
        var (platform, client, _) = await HeldAsync(fetching, clock, ct);
        await using (platform)
        using (client)
        {
            try
            {
                var asked = clock.GetUtcNow();
                using var answer = await LookupAsync(client, 30, ct);
                Assert.Equal((HttpStatusCode.OK, "application/x-ndjson"), (answer.StatusCode, answer.Content.Headers.ContentType?.MediaType));
                using var reader = new StreamReader(await answer.Content.ReadAsStreamAsync(ct));

                var lines = await LinesToTheEndAsync(reader, clock, ct);

                Assert.Equal(FastId, (string?)lines[0]["pageId"]);
                var heartbeats = lines.Skip(1).SkipLast(1).ToList();
                Assert.NotEmpty(heartbeats);
                Assert.All(heartbeats, h => Assert.True(JsonNode.DeepEquals(JsonNode.Parse($$"""{"schemaVersion":2,"waiting":["{{SlowId}}"]}"""), h)));
                Assert.True(JsonNode.DeepEquals(JsonNode.Parse($$"""{"schemaVersion":2,"complete":true,"pending":["{{SlowId}}"]}"""), lines[^1]));
                Assert.True(clock.GetUtcNow() - asked >= TimeSpan.FromSeconds(30));
            }
            finally
            {
                fetching.Set();
            }
        }
    }

    // The slow page's fetch released during the wait: its line comes as it settles, then the last line with none pending,
    // before the wait is over (the page settles while the clock stands; one step later it is answered).
    [Fact]
    public async Task A_page_that_settles_during_the_wait_comes_in_the_same_answer()
    {
        var ct = TestContext.Current.CancellationToken;
        using var fetching = new ManualResetEventSlim();
        var clock = new ManualTimeProvider(T0);
        var (platform, client, _) = await HeldAsync(fetching, clock, ct);
        await using (platform)
        using (client)
        {
            var asked = clock.GetUtcNow();
            using var answer = await LookupAsync(client, 30, ct);
            using var reader = new StreamReader(await answer.Content.ReadAsStreamAsync(ct));
            Assert.Equal(FastId, (string?)(await NextLineAsync(reader, clock, ct))!["pageId"]);
            fetching.Set();
            await Read(client, SlowId, ct); // settled in the store before the clock moves on: the next poll finds it

            var lines = (await LinesToTheEndAsync(reader, clock, ct)).Where(l => l["waiting"] is null).ToList();

            Assert.Equal((SlowId, "READ"), ((string)lines[0]["pageId"]!, (string)lines[0]["document"]!["status"]!));
            Assert.True(JsonNode.DeepEquals(JsonNode.Parse("""{"schemaVersion":2,"complete":true,"pending":[]}"""), lines[1]));
            Assert.True(clock.GetUtcNow() - asked < TimeSpan.FromSeconds(30));
        }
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
        var log = new PlatformApiTests.EveryLog();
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

    [Theory]
    [InlineData("/v1/documents")]
    [InlineData("/v1/readings")]
    public async Task A_body_over_the_limit_is_a_413_problem_and_no_server_error_is_logged(string path)
    {
        var ct = TestContext.Current.CancellationToken;
        var log = new PlatformApiTests.EveryLog();
        // The body limit is Kestrel's: a real server on a dynamic port (RequestLimitTests).
        await using var platform = Platform(Web(Article()), new ManualTimeProvider(T0), new Model(StageReaderNames.Classifier, LegalStage.Indicted), "Information", log, null,
            ("Api:MaxRequestBytes", "1024"), ("urls", "http://127.0.0.1:0"));
        platform.UseKestrel();
        platform.StartServer();
        using var client = platform.CreateClient();

        using var answer = await client.PostAsync(path, Urls("https://news.example.test/" + new string('a', 2048)), ct);

        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, answer.StatusCode);
        var problem = JsonNode.Parse(await answer.Content.ReadAsStringAsync(ct))!;
        // The exception handler answers after the endpoint is left: no route, and never the path.
        Assert.Equal(("/api/codes/HTTP_ERROR", "POST", (string?)null), ((string?)problem["type"], (string?)problem["errors"]![0]!["method"], (string?)problem["errors"]![0]!["route"]));
        Assert.DoesNotContain(path, problem.ToJsonString(), StringComparison.Ordinal);
        Assert.DoesNotContain(log.Entries, e => e.StartsWith("Error", StringComparison.Ordinal) || e.StartsWith("Critical", StringComparison.Ordinal));
        Assert.DoesNotContain(log.Entries, e => e.Contains("BadHttpRequestException", StringComparison.Ordinal));
    }
}

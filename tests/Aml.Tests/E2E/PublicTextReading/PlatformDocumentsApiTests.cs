using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Aml.Core.PublicTextReading.Documents;
using Aml.Core.PublicTextReading.Stages;
using Aml.Infra.PublicTextReading.Persistence;
using Aml.Infra.PublicTextReading.Web;
using Aml.Infra.PublicTextReading.Web.Fetch;
using Aml.Services.Jobs;
using Aml.Services.Ports;
using Aml.Services.PublicTextReading.Documents;
using Dapper;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Aml.Tests.E2E.PublicTextReading;

[EndToEnd(typeof(DocumentReceiver))]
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

    private sealed class ObservedStore : IDocumentStore
    {
        private int _polls;
        public DocumentStore Inner { get; set; } = null!;
        public int Polls => Volatile.Read(ref _polls);
        public CancellationToken LastPoll { get; private set; }
        public bool Fail { get; set; }

        public Task<IReadOnlyList<DocumentReceipt>> GetReceiptsAsync(IReadOnlyList<DocumentId> documentIds, CancellationToken ct)
        {
            LastPoll = ct;
            Interlocked.Increment(ref _polls);
            return Fail ? throw new InvalidOperationException("The store failed.") : Inner.GetReceiptsAsync(documentIds, ct);
        }

        public Task<DocumentUnderJob?> GetAsync(DocumentId documentId, CancellationToken ct) => Inner.GetAsync(documentId, ct);
        public Task<IReadOnlyList<DocumentUnderJob>> GetAllAsync(IReadOnlyList<DocumentId> documentIds, CancellationToken ct) => Inner.GetAllAsync(documentIds, ct);
        public Task<IReadOnlyList<StoredDocument>> SubmittedAsync(IReadOnlyList<DocumentId> documentIds, bool transient, DateTimeOffset now, DateTimeOffset before, CancellationToken ct) =>
            Inner.SubmittedAsync(documentIds, transient, now, before, ct);
        public Task<IReadOnlyList<DocumentReceipt>> QueueAsync(IReadOnlyList<(DocumentReceipt Document, NewJob Job)> documents, bool transient, CancellationToken ct) => Inner.QueueAsync(documents, transient, ct);
        public Task<bool> SaveAsync(DocumentUnderJob stored, CancellationToken ct) => Inner.SaveAsync(stored, ct);
        public Task<int> QueueStrandedAsync(DateTimeOffset before, Func<DocumentReceipt, NewJob> job, CancellationToken ct) => Inner.QueueStrandedAsync(before, job, ct);
    }

    private const string Fast = "https://news.example.test/case/1", Slow = "https://slow.example.test/case/2";
    private static readonly string FastId = DocumentId.Of(Fast).ToString(), SlowId = DocumentId.Of(Slow).ToString();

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
            services: s => s.AddSingleton<IDocumentStore>(sp =>
            {
                store.Inner = new DocumentStore(sp.GetRequiredService<Aml.Infra.Persistence.SqliteDatabase>());
                return store;
            }));
        var client = platform.CreateClient();
        using (await client.PostAsync("/v1/documents", Urls(Fast, Slow), ct)) { }
        await Read(client, FastId, ct);
        return (platform, client, store);
    }

    private static async Task<HttpResponseMessage> LookupAsync(HttpClient client, int waitSeconds, CancellationToken ct)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, "/v1/documents/lookup") { Content = Json(new { documentIds = new[] { FastId, SlowId }, waitSeconds }) };
        return await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct);
    }

    private static async Task<bool> StepAsync(ManualTimeProvider clock, Func<bool> done, CancellationToken ct)
    {
        await Wait.UntilAsync(() => Task.FromResult(done() || clock.FiresWithin(DocumentReceiver.SettlePoll)), ready => ready, "the platform to wait on its clock", ct);
        if (done()) return false;
        clock.Advance(DocumentReceiver.SettlePoll);
        return true;
    }

    private static async Task<JsonNode?> NextLineAsync(StreamReader reader, ManualTimeProvider clock, CancellationToken ct)
    {
        var line = reader.ReadLineAsync(ct).AsTask();
        while (await StepAsync(clock, () => line.IsCompleted, ct)) { }
        return await line is { } text ? JsonNode.Parse(text) : null;
    }

    private static StringContent Json(object body) => new(JsonSerializer.Serialize(body), Encoding.UTF8, "application/json");

    private static StringContent Urls(params string[] urls) => Json(new { urls });

    private static async Task<List<JsonNode>> Lines(HttpResponseMessage answer, CancellationToken ct) =>
        [.. (await answer.Content.ReadAsStringAsync(ct)).Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(l => JsonNode.Parse(l)!)];

    private static async Task<JsonNode> Read(HttpClient client, string documentId, CancellationToken ct) =>
        await Wait.UntilAsync(async () => JsonNode.Parse(await client.GetStringAsync($"/v1/documents/{documentId}", ct))!,
            d => (string?)d["document"]!["status"] != "PENDING", "the page to be read", ct);

    [Fact]
    public async Task A_url_is_fetched_by_a_job_here_and_read_as_the_one_application_reads_it_and_only_document_and_job_rows_are_kept()
    {
        var ct = TestContext.Current.CancellationToken;
        var clock = new ManualTimeProvider(T0);
        var reader = new Model(StageReaderNames.Classifier, LegalStage.Indicted);
        await using var platform = Platform(Web(Article()), clock, reader);
        using var client = platform.CreateClient();

        using var posted = await client.PostAsync("/v1/documents", Urls("https://News.Example.test/case/7?utm_source=feed#top"), ct);

        const string canonical = "https://news.example.test/case/7";
        var documentId = DocumentId.Of(canonical).ToString();
        Assert.Equal(HttpStatusCode.OK, posted.StatusCode);
        var expectedQueued = $$$"""{"schemaVersion":2,"documents":[{"receipt":{"documentId":"{{{documentId}}}","url":"{{{canonical}}}","status":"PENDING","requestedAt":"2026-12-05T00:00:00+00:00"}}]}""";
        var queued = await Lines(posted, ct);
        Assert.Equal("application/x-ndjson", posted.Content.Headers.ContentType?.MediaType);
        Assert.True(JsonNode.DeepEquals(JsonNode.Parse(expectedQueued), queued[0]), queued[0].ToJsonString());

        var read = await Read(client, documentId, ct);
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync($"/v1/documents/{documentId[..16]}", ct)).StatusCode);

        using var oneApplicationDb = new TestDatabase();
        var oneApplication = new LocalDocuments(new DocumentStore(oneApplicationDb.Db),
            (u, c) => WebPages.ReadAsync(new PoliteFetcher("test-agent", TimeSpan.Zero, WebStub.Dns(), Web(Article()), clock), u, c), clock, stageReaders: [reader]);
        await oneApplication.SubmitOneAsync(canonical, transient: false, ct);
        await new JobDispatcher(JobStoreExtensions.Jobs(oneApplicationDb.Db), new BatchOptions(), clock, oneApplication.Fetcher).RunOnceAsync(ct);
        var stored = (await oneApplication.GetAsync(DocumentId.Parse(documentId), ct))!;
        Assert.Equal(DocumentStatus.Read, stored.Status);
        Assert.True(JsonNode.DeepEquals(JsonSerializer.SerializeToNode(stored with { Text = null }, AmlJson.Options), read["document"]), read.ToJsonString());
        using var withText = await client.PostAsync("/v1/documents/lookup", Json(new { documentIds = new[] { documentId }, includeText = true }), ct);
        Assert.True(JsonNode.DeepEquals(JsonSerializer.SerializeToNode(stored, AmlJson.Options), (await Lines(withText, ct))[0]["document"]));
        Assert.Equal((2, "WEB_PAGE", $"WEB:{documentId}"), ((int)read["schemaVersion"]!, (string?)read["document"]!["source"], (string?)read["document"]!["documentKey"]));

        var readReceipt = JsonNode.Parse($$$"""{"documentId":"{{{documentId}}}","url":"{{{canonical}}}","status":"READ","requestedAt":"2026-12-05T00:00:00+00:00","fetchedAt":{{{read["document"]!["fetchedAt"]!.ToJsonString()}}}}""");
        using var again = await client.PostAsync("/v1/documents", Urls(canonical), ct);
        var againLines = await Lines(again, ct);
        Assert.True(JsonNode.DeepEquals(readReceipt, againLines[0]["documents"]![0]!["receipt"]), againLines[0].ToJsonString());
        Assert.True(JsonNode.DeepEquals(JsonNode.Parse($$"""{"schemaVersion":2,"documentId":"{{documentId}}","document":{{read["document"]!.ToJsonString()}}}"""), againLines[1]), againLines[1].ToJsonString());
        Assert.True(JsonNode.DeepEquals(JsonNode.Parse("""{"schemaVersion":2,"end":true,"complete":true,"pending":[]}"""), againLines[2]));
        await using var db = new SqliteConnection(platform.ConnectionString);
        await Wait.UntilAsync(() => db.ExecuteScalarAsync<long>("SELECT COUNT(*) FROM job WHERE job_type = 'FETCH_PAGE' AND status = 'SUCCEEDED'"),
            n => n == 1, "the page job to complete", ct);
        clock.Advance(TimeSpan.FromDays(400));
        using var later = await client.PostAsync("/v1/documents", Urls(canonical), ct);
        Assert.True(JsonNode.DeepEquals(readReceipt, (await Lines(later, ct))[0]["documents"]![0]!["receipt"]));

        using var looked = await client.PostAsync("/v1/documents/lookup", Json(new { documentIds = new[] { new string('0', 64), documentId, "QZMARK7" } }), ct);
        var lines = await Lines(looked, ct);
        Assert.Equal((HttpStatusCode.OK, "application/x-ndjson"), (looked.StatusCode, looked.Content.Headers.ContentType?.MediaType));
        Assert.True(JsonNode.DeepEquals(JsonNode.Parse($$"""
            [{"schemaVersion":2,"documentId":"QZMARK7","document":null},
             {"schemaVersion":2,"documentId":"{{new string('0', 64)}}","document":null},
             {"schemaVersion":2,"documentId":"{{documentId}}","document":{{read["document"]!.ToJsonString()}}},
             {"schemaVersion":2,"end":true,"complete":true,"pending":[]}]
            """), new JsonArray([.. lines])), string.Join('\n', lines.Select(l => l.ToJsonString())));

        var tables = await db.QueryAsync<string>("SELECT name FROM sqlite_master WHERE type = 'table' AND name NOT LIKE 'sqlite_%'");
        var written = new List<string>();
        foreach (var table in tables)
            if (await db.ExecuteScalarAsync<long>($"SELECT COUNT(*) FROM \"{table}\"") > 0) written.Add(table);
        Assert.Equal(["document", "job", "schemaversions"], written.Select(t => t.ToLowerInvariant()).Order(StringComparer.Ordinal));
        Assert.Equal(1, await db.ExecuteScalarAsync<long>("SELECT COUNT(*) FROM job"));
        SqliteConnection.ClearPool(db);
    }

    [Fact]
    public async Task A_url_that_cannot_be_fetched_is_an_entry_naming_the_rule()
    {
        var ct = TestContext.Current.CancellationToken;
        var web = Web(Article());
        await using var platform = Platform(web, new ManualTimeProvider(T0), new Model(StageReaderNames.Classifier, LegalStage.Indicted));
        using var client = platform.CreateClient();

        using var answer = await client.PostAsync("/v1/documents", new StringContent("""{"urls":["https://user:secret@news.example.test/a",null]}""", Encoding.UTF8, "application/json"), ct);

        Assert.Equal(HttpStatusCode.OK, answer.StatusCode);
        var lines = await Lines(answer, ct);
        Assert.True(JsonNode.DeepEquals(JsonNode.Parse("""[{"schemaVersion":2,"documents":[{"rule":"a user name or password in the URL"},{"rule":"no URL"}]},{"schemaVersion":2,"end":true,"complete":true,"pending":[]}]"""),
            new JsonArray([.. lines])), string.Join('\n', lines.Select(l => l.ToJsonString())));
        Assert.Empty(web.Requested);
    }

    [Theory]
    [InlineData("/v1/documents", "null", "urls", "MISSING")]
    [InlineData("/v1/documents", """{"urls":[]}""", "urls", "MISSING")]
    [InlineData("/v1/documents", "501", "urls", "COUNT")]
    [InlineData("/v1/documents", """{"urls":""", "body", "MALFORMED")]
    [InlineData("/v1/documents", """{"urls":["https://news.example.test/1"],"transient":true}""", "body", "UNKNOWN_FIELD")]
    [InlineData("/v1/documents", """{"urls":["https://news.example.test/1"],"waitSeconds":301}""", "waitSeconds", "RANGE")]
    [InlineData("/v1/documents/lookup", """{"documentIds":[]}""", "documentIds", "MISSING")]
    [InlineData("/v1/documents/lookup", "501", "documentIds", "COUNT")]
    [InlineData("/v1/documents/lookup", """{"documentIds":["a"],"waitSeconds":-1}""", "waitSeconds", "RANGE")]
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
        Assert.Equal((HttpStatusCode.BadRequest, "/api/v1/codes/INVALID_REQUEST", parameter, problem),
            (answer.StatusCode, (string?)refusal["type"], (string?)refusal["errors"]![0]!["parameter"], (string?)refusal["errors"]![0]!["problem"]));
        await using var db = new SqliteConnection(platform.ConnectionString);
        Assert.Equal((0, 0L), (web.Requested.Count, await db.ExecuteScalarAsync<long>("SELECT COUNT(*) FROM job")));
        SqliteConnection.ClearPool(db);
    }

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
                Assert.Equal(FastId, (string?)(await NextLineAsync(reader, clock, ct))!["documentId"]);
                store.Fail = true;

                var rest = new List<JsonNode>();
                try
                {
                    while (await NextLineAsync(reader, clock, ct) is { } line) rest.Add(line);
                }
                catch (Exception e) when (e is IOException or HttpRequestException)
                {
                }

                Assert.True(store.Polls > 0);
                Assert.All(rest, l => Assert.Null(l["end"]));
            }
            finally
            {
                fetching.Set();
            }
        }
    }

    [Theory]
    [InlineData("0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef")]
    [InlineData("QZMARK7-chang-wen-hua")]
    public async Task A_document_id_of_another_shape_or_no_document_is_404_with_the_route_template_only(string documentId)
    {
        var ct = TestContext.Current.CancellationToken;
        await using var platform = Platform(Web(Article()), new ManualTimeProvider(T0), new Model(StageReaderNames.Classifier, LegalStage.Indicted));
        using var client = platform.CreateClient();

        using var answer = await client.GetAsync($"/v1/documents/{documentId}", ct);

        Assert.Equal(HttpStatusCode.NotFound, answer.StatusCode);
        var problem = JsonNode.Parse(await answer.Content.ReadAsStringAsync(ct))!;
        Assert.Equal(("/api/v1/codes/NOT_FOUND", "GET", "/v1/documents/{documentId}"),
            ((string?)problem["type"], (string?)problem["errors"]![0]!["method"], (string?)problem["errors"]![0]!["route"]));
        Assert.DoesNotContain(documentId, problem.ToJsonString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Nothing_of_a_url_or_a_page_is_logged()
    {
        var ct = TestContext.Current.CancellationToken;
        var log = new EveryLog();
        await using var platform = Platform(Web(Article("QZTEXT9")), new ManualTimeProvider(T0), new Model(StageReaderNames.LanguageModel, null), "Trace", log, null,
            ("Batch:MaxAttempts", "1"));
        using var client = platform.CreateClient();

        using var posted = await client.PostAsync("/v1/documents", Urls("https://news.example.test/QZPATH9/story?id=QZQUERY9"), ct);
        var documentId = (string)(await Lines(posted, ct))[0]["documents"]![0]!["receipt"]!["documentId"]!;
        var read = await Read(client, documentId, ct);
        using var refused = await client.PostAsync("/v1/documents", Urls("https://QZHOST9.example.test:8443/QZPATH9"), ct);

        Assert.Equal(("READ", "a port other than 80 or 443"), ((string?)read["document"]!["status"], (string?)(await Lines(refused, ct))[0]["documents"]![0]!["rule"]));
        Assert.Contains(log.Entries, e => e.Contains("gave no answer", StringComparison.Ordinal));
        string[] markers = ["QZPATH9", "QZQUERY9", "QZTEXT9", "張文華", "李小華"];
        Assert.DoesNotContain(log.Entries, e => markers.Any(m => e.Contains(m, StringComparison.Ordinal)));
        var refusal = await refused.Content.ReadAsStringAsync(ct);
        Assert.DoesNotContain(markers.Append("QZHOST9"), m => refusal.Contains(m, StringComparison.Ordinal));
    }
}

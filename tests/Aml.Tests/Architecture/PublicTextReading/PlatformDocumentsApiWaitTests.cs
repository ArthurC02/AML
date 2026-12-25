using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Aml.Core.PublicTextReading.Documents;
using Aml.Core.PublicTextReading.Stages;
using Aml.Infra.PublicTextReading.Persistence;
using Aml.Infra.PublicTextReading.Web.Fetch;
using Aml.Services.Ports;
using Aml.Services.PublicTextReading.Documents;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Aml.Tests.Architecture.PublicTextReading;

[Architecture(typeof(DocumentReceiver))]
public sealed class PlatformDocumentsApiWaitTests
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

    private static async Task<List<JsonNode>> Lines(HttpResponseMessage answer, CancellationToken ct) =>
        [.. (await answer.Content.ReadAsStringAsync(ct)).Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(l => JsonNode.Parse(l)!)];

    private static async Task<JsonNode> Read(HttpClient client, string documentId, CancellationToken ct) =>
        await Wait.UntilAsync(async () => JsonNode.Parse(await client.GetStringAsync($"/v1/documents/{documentId}", ct))!,
            d => (string?)d["document"]!["status"] != "PENDING", "the page to be read", ct);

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

        using var answer = await client.PostAsync("/v1/documents/lookup", Json(new { documentIds = ids, waitSeconds }), ct);

        var lines = await Lines(answer, ct);
        Assert.Equal(HttpStatusCode.OK, answer.StatusCode);
        Assert.Equal(ids, lines.SkipLast(1).Select(l => (string)l["documentId"]!));
        Assert.All(lines.SkipLast(1), l => Assert.Null(l["document"]));
        Assert.True(JsonNode.DeepEquals(JsonNode.Parse("""{"schemaVersion":2,"end":true,"complete":true,"pending":[]}"""), lines[^1]));
    }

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
                    Assert.Equal(FastId, (string?)(await NextLineAsync(reader, clock, ct))!["documentId"]);
                    while (await StepAsync(clock, () => store.Polls > 0, ct)) { }
                    Assert.False(store.LastPoll.IsCancellationRequested);
                }
                await Wait.UntilAsync(() => Task.FromResult(store.LastPoll.IsCancellationRequested), cancelled => cancelled, "the reading to be cancelled", ct);
            }
            finally
            {
                fetching.Set();
            }
            await Read(client, SlowId, ct);

            using var again = await client.PostAsync("/v1/documents/lookup", Json(new { documentIds = new[] { FastId, SlowId } }), ct);
            var lines = await Lines(again, ct);
            Assert.Equal([(FastId, "READ"), (SlowId, "READ")], lines.SkipLast(1).Select(l => ((string)l["documentId"]!, (string)l["document"]!["status"]!)));
            Assert.True(JsonNode.DeepEquals(JsonNode.Parse("""{"schemaVersion":2,"end":true,"complete":true,"pending":[]}"""), lines[^1]));
        }
    }

    [Fact]
    public async Task The_wait_passing_ends_the_answer_with_the_document_still_fetching_pending()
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

                Assert.Equal(FastId, (string?)lines[0]["documentId"]);
                var heartbeats = lines.Skip(1).SkipLast(1).ToList();
                Assert.NotEmpty(heartbeats);
                Assert.All(heartbeats, h => Assert.True(JsonNode.DeepEquals(JsonNode.Parse($$"""{"schemaVersion":2,"waiting":["{{SlowId}}"]}"""), h)));
                Assert.True(JsonNode.DeepEquals(JsonNode.Parse($$"""{"schemaVersion":2,"end":true,"complete":false,"pending":["{{SlowId}}"]}"""), lines[^1]));
                Assert.True(clock.GetUtcNow() - asked >= TimeSpan.FromSeconds(30));
            }
            finally
            {
                fetching.Set();
            }
        }
    }

    [Fact]
    public async Task A_document_that_settles_during_the_wait_comes_in_the_same_answer()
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
            Assert.Equal(FastId, (string?)(await NextLineAsync(reader, clock, ct))!["documentId"]);
            fetching.Set();
            await Read(client, SlowId, ct);

            var lines = (await LinesToTheEndAsync(reader, clock, ct)).Where(l => l["waiting"] is null).ToList();

            Assert.Equal((SlowId, "READ"), ((string)lines[0]["documentId"]!, (string)lines[0]["document"]!["status"]!));
            Assert.True(JsonNode.DeepEquals(JsonNode.Parse("""{"schemaVersion":2,"end":true,"complete":true,"pending":[]}"""), lines[1]));
            Assert.True(clock.GetUtcNow() - asked < TimeSpan.FromSeconds(30));
        }
    }

    [Fact]
    public async Task ReadUrls_names_every_document_first_and_a_caller_cut_off_goes_on_by_the_document_ids()
    {
        var ct = TestContext.Current.CancellationToken;
        using var fetching = new ManualResetEventSlim();
        var clock = new ManualTimeProvider(T0);
        var (platform, client, _) = await HeldAsync(fetching, clock, ct);
        await using (platform)
        using (client)
        {
            string[] ids;
            try
            {
                using var request = new HttpRequestMessage(HttpMethod.Post, "/v1/documents") { Content = Json(new { urls = new[] { Slow, Fast }, waitSeconds = 300, includeText = true }) };
                using var answer = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct);
                using var reader = new StreamReader(await answer.Content.ReadAsStreamAsync(ct));
                var documents = (await NextLineAsync(reader, clock, ct))!["documents"]!.AsArray().Select(p => p!["receipt"]!).ToList();
                Assert.Equal([(SlowId, "PENDING"), (FastId, "READ")], documents.Select(p => ((string)p["documentId"]!, (string)p["status"]!)));
                ids = [.. documents.Select(p => (string)p["documentId"]!)];
                var fast = (await NextLineAsync(reader, clock, ct))!;
                Assert.Equal(FastId, (string?)fast["documentId"]);
                Assert.Contains("被告張文華（男，45歲）涉嫌詐欺", (string?)fast["document"]!["text"], StringComparison.Ordinal);
            }
            finally
            {
                fetching.Set();
            }
            await Read(client, SlowId, ct);

            using var resumed = await client.PostAsync("/v1/documents/lookup", Json(new { documentIds = ids, waitSeconds = 300 }), ct);

            Assert.Equal([(SlowId, "READ"), (FastId, "READ")], (await Lines(resumed, ct)).SkipLast(1).Select(l => ((string)l["documentId"]!, (string)l["document"]!["status"]!)));
        }
    }

    [Theory]
    [InlineData("/v1/documents")]
    [InlineData("/v1/readings")]
    public async Task A_body_over_the_limit_is_a_413_problem_and_no_server_error_is_logged(string path)
    {
        var ct = TestContext.Current.CancellationToken;
        var log = new EveryLog();
        await using var platform = Platform(Web(Article()), new ManualTimeProvider(T0), new Model(StageReaderNames.Classifier, LegalStage.Indicted), "Information", log, null,
            ("Api:MaxRequestBytes", "1024"), ("urls", "http://127.0.0.1:0"));
        platform.UseKestrel();
        platform.StartServer();
        using var client = platform.CreateClient();

        using var answer = await client.PostAsync(path, Urls("https://news.example.test/" + new string('a', 2048)), ct);

        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, answer.StatusCode);
        var problem = JsonNode.Parse(await answer.Content.ReadAsStringAsync(ct))!;
        Assert.Equal(("/api/v1/codes/HTTP_ERROR", "The body is over 1024 bytes.", "body", "SIZE"),
            ((string?)problem["type"], (string?)problem["detail"], (string?)problem["errors"]![0]!["parameter"], (string?)problem["errors"]![0]!["problem"]));
        Assert.DoesNotContain(path, problem.ToJsonString(), StringComparison.Ordinal);
        Assert.DoesNotContain(log.Entries, e => e.StartsWith("Error", StringComparison.Ordinal) || e.StartsWith("Critical", StringComparison.Ordinal));
        Assert.DoesNotContain(log.Entries, e => e.Contains("BadHttpRequestException", StringComparison.Ordinal));
    }
}

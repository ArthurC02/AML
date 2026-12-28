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

namespace Aml.Tests;

internal sealed record DocumentsPlatform(WebStub Pages, TimeProvider Clock)
{
    internal static readonly DateTimeOffset T0 = new(2026, 12, 5, 0, 0, 0, TimeSpan.Zero);

    public IStageReader Reader { get; init; } = new FixedStageReader(StageReaderNames.Classifier, LegalStage.Indicted);
    public string LogLevel { get; init; } = "Warning";
    public ILoggerProvider? Log { get; init; }
    public Action<IServiceCollection>? Services { get; init; }
    public (string, string)[] Settings { get; init; } = [];

    public PlatformHost Start() => new(s =>
    {
        s.AddSingleton(Clock).AddSingleton(Reader).AddSingleton(new PoliteFetcher("test-agent", TimeSpan.Zero, WebStub.Dns(), Pages, Clock));
        if (Log is not null) s.AddSingleton(Log);
        Services?.Invoke(s);
    }, LogLevel, "Development", Settings);

    internal static string Article(string marker = "") =>
        $"<html><body><article><h1>詐欺案起訴</h1><p>被告張文華（男，45歲）涉嫌詐欺{marker}，遭臺北地檢署提起公訴。</p><p>證人李小華到庭。</p></article></body></html>";

    internal static WebStub Web(string article) =>
        new(u => u.AbsolutePath == "/robots.txt" ? (HttpStatusCode.NotFound, "text/plain", []) : (HttpStatusCode.OK, "text/html", Encoding.UTF8.GetBytes(article)));

    internal static StringContent Json(object body) => new(JsonSerializer.Serialize(body), Encoding.UTF8, "application/json");

    internal static StringContent Urls(params string[] urls) => Json(new { urls });

    internal static async Task<List<JsonNode>> Lines(HttpResponseMessage answer, CancellationToken ct) =>
        [.. (await answer.Content.ReadAsStringAsync(ct)).Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(l => JsonNode.Parse(l)!)];

    internal static async Task<JsonNode> Read(HttpClient client, string documentId, CancellationToken ct) =>
        await Wait.UntilAsync(async () => JsonNode.Parse(await client.GetStringAsync($"/v1/documents/{documentId}", ct))!,
            d => (string?)d["document"]!["status"] != "PENDING", "the page to be read", ct);
}

internal sealed class SlowPagePlatform : IAsyncDisposable
{
    private const string Fast = "https://news.example.test/case/1";
    public const string Slow = "https://slow.example.test/case/2";
    public static readonly string FastId = DocumentId.Of(Fast).ToString(), SlowId = DocumentId.Of(Slow).ToString();

    private readonly ManualResetEventSlim _fetching = new();
    private readonly PlatformHost _platform;

    private SlowPagePlatform(CancellationToken ct)
    {
        var web = new WebStub(u =>
        {
            if (u.AbsolutePath == "/robots.txt") return (HttpStatusCode.NotFound, "text/plain", []);
            if (u.Host == "slow.example.test") _fetching.Wait(ct);
            return (HttpStatusCode.OK, "text/html", Encoding.UTF8.GetBytes(DocumentsPlatform.Article()));
        });
        _platform = new DocumentsPlatform(web, Clock) { Services = s => s.AddSingleton<IDocumentStore>(Observed) }.Start();
        Client = _platform.CreateClient();
    }

    public ManualTimeProvider Clock { get; } = new(DocumentsPlatform.T0);
    public HttpClient Client { get; }
    public ObservedDocumentStore Store { get; } = new();

    private ObservedDocumentStore Observed(IServiceProvider services)
    {
        Store.Inner = new DocumentStore(services.GetRequiredService<Aml.Infra.Persistence.SqliteDatabase>());
        return Store;
    }

    public static async Task<SlowPagePlatform> StartAsync(CancellationToken ct)
    {
        var platform = new SlowPagePlatform(ct);
        using (await platform.Client.PostAsync("/v1/documents", DocumentsPlatform.Urls(Fast, Slow), ct)) { }
        await DocumentsPlatform.Read(platform.Client, FastId, ct);
        return platform;
    }

    public void LetTheSlowPageCome() => _fetching.Set();

    public Task<HttpResponseMessage> LookupAsync(int waitSeconds, CancellationToken ct) =>
        AskAsync("/v1/documents/lookup", new { documentIds = new[] { FastId, SlowId }, waitSeconds }, ct);

    public Task<HttpResponseMessage> ReadUrlsAsync(CancellationToken ct) => AskAsync("/v1/documents", new { urls = new[] { Slow, Fast }, waitSeconds = 300, includeText = true }, ct);

    private async Task<HttpResponseMessage> AskAsync(string path, object body, CancellationToken ct)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, path) { Content = DocumentsPlatform.Json(body) };
        return await Client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct);
    }

    public async Task<bool> StepAsync(Func<bool> done, CancellationToken ct)
    {
        await Wait.UntilAsync(() => Task.FromResult(done() || Clock.FiresWithin(DocumentReceiver.SettlePoll)), ready => ready, "the platform to wait on its clock", ct);
        if (done()) return false;
        Clock.Advance(DocumentReceiver.SettlePoll);
        return true;
    }

    public async Task<JsonNode?> NextLineAsync(StreamReader reader, CancellationToken ct)
    {
        var line = reader.ReadLineAsync(ct).AsTask();
        while (await StepAsync(() => line.IsCompleted, ct)) { }
        return await line is { } text ? JsonNode.Parse(text) : null;
    }

    public async Task<List<JsonNode>> LinesToTheEndAsync(StreamReader reader, CancellationToken ct)
    {
        var lines = new List<JsonNode>();
        while (lines is not [.., { } last] || last["complete"] is null)
        {
            if (await NextLineAsync(reader, ct) is not { } line) return lines;
            lines.Add(line);
        }
        return lines;
    }

    public async ValueTask DisposeAsync()
    {
        _fetching.Set();
        Client.Dispose();
        await _platform.DisposeAsync();
        _fetching.Dispose();
    }
}

internal sealed class ObservedDocumentStore : IDocumentStore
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
    public Task<IReadOnlyList<StoredDocument>> SubmittedAsync(IReadOnlyList<DocumentId> documentIds, bool transient, TransientPeriod period, CancellationToken ct) =>
        Inner.SubmittedAsync(documentIds, transient, period, ct);
    public Task<IReadOnlyList<DocumentReceipt>> QueueAsync(IReadOnlyList<(DocumentReceipt Document, NewJob Job)> documents, bool transient, CancellationToken ct) => Inner.QueueAsync(documents, transient, ct);
    public Task<bool> SaveAsync(DocumentUnderJob stored, CancellationToken ct) => Inner.SaveAsync(stored, ct);
    public Task<int> QueueStrandedAsync(DateTimeOffset before, Func<DocumentReceipt, NewJob> job, CancellationToken ct) => Inner.QueueStrandedAsync(before, job, ct);
}

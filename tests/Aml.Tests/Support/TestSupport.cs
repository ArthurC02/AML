using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net;
using Aml.Infra.Persistence;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Data.Sqlite;

namespace Aml.Tests;

public sealed class TestDatabase : IDisposable
{
    private static readonly Lazy<string> Template = new(() =>
    {
        var path = NewPath();
        new SqliteDatabase(ConnectionStringFor(path)).Upgrade();
        using (var c = new SqliteConnection(ConnectionStringFor(path))) SqliteConnection.ClearPool(c);
        AppDomain.CurrentDomain.ProcessExit += (_, _) => File.Delete(path);
        return path;
    });

    public TestDatabase()
    {
        File.Copy(Template.Value, Path);
        Db = new SqliteDatabase(ConnectionString);
    }

    public string Path { get; } = NewPath();
    public string ConnectionString => ConnectionStringFor(Path);
    public SqliteDatabase Db { get; }

    public static string ConnectionStringFor(string path) => $"Data Source={path}";

    public static string NewPath() => System.IO.Path.Combine(System.IO.Path.GetTempPath(), $"aml-test-{Guid.NewGuid():N}.db");

    public void Dispose()
    {
        using (var c = new SqliteConnection(ConnectionString)) SqliteConnection.ClearPool(c);
        foreach (var suffix in new[] { "", "-wal", "-shm" }) File.Delete(Path + suffix);
    }
}

public sealed class ApiHost : WebApplicationFactory<Program>
{
    private readonly TestDatabase _db = new();

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseSetting("Database:ConnectionString", _db.ConnectionString);
        builder.UseSetting("Batch:PollInterval", "00:00:00.020");
        builder.UseSetting("Logging:LogLevel:Default", "Warning");
        builder.ConfigureTestServices(RealTimeJobWorker.Use);
    }

    public override async ValueTask DisposeAsync()
    {
        await base.DisposeAsync();
        _db.Dispose();
    }

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);
        if (disposing) _db.Dispose();
    }
}

public sealed class ManualTimeProvider(DateTimeOffset start) : TimeProvider
{
    private static readonly SemaphoreSlim Gate = new(1, 1);
    private readonly List<ManualTimer> _timers = [];
    private DateTimeOffset _now = start;

    public override DateTimeOffset GetUtcNow() { using var held = Hold(); return _now; }
    public override long GetTimestamp() => GetUtcNow().UtcTicks;
    public override long TimestampFrequency => TimeSpan.TicksPerSecond;

    public int TimersPending { get { using var held = Hold(); return _timers.Count; } }

    public bool FiresWithin(TimeSpan span) { using var held = Hold(); return _timers.Any(t => t.Due <= _now + span); }

    public void Advance(TimeSpan by)
    {
        foreach (var t in Due(by)) t.Fire();
    }

    public async Task<T> PassUntilAsync<T>(Task<T> running, int seconds = 1)
    {
        while (!running.IsCompleted)
        {
            if (FiresWithin(TimeSpan.FromSeconds(seconds))) Advance(TimeSpan.FromSeconds(1));
            await Task.Yield();
        }
        return await running;
    }

    private List<ManualTimer> Due(TimeSpan by)
    {
        using var held = Hold();
        _now += by;
        List<ManualTimer> due = [.. _timers.Where(t => t.Due <= _now)];
        _timers.RemoveAll(due.Contains);
        return due;
    }

    private static Held Hold()
    {
        Gate.Wait();
        return new Held(Gate);
    }

    private readonly struct Held(SemaphoreSlim gate) : IDisposable
    {
        public void Dispose() => gate.Release();
    }

    public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
    {
        var timer = new ManualTimer(this, callback, state);
        timer.Change(dueTime, period);
        return timer;
    }

    private sealed class ManualTimer(ManualTimeProvider clock, TimerCallback callback, object? state) : ITimer
    {
        public DateTimeOffset Due { get; private set; }

        public void Fire() => callback(state);

        public bool Change(TimeSpan dueTime, TimeSpan period)
        {
            if (!Schedule(dueTime)) return true;
            if (dueTime <= TimeSpan.Zero) clock.Advance(TimeSpan.Zero);
            return true;
        }

        private bool Schedule(TimeSpan dueTime)
        {
            using var held = Hold();
            clock._timers.Remove(this);
            if (dueTime == Timeout.InfiniteTimeSpan) return false;
            Due = clock._now + dueTime;
            clock._timers.Add(this);
            return true;
        }

        public void Dispose() => Change(Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);

        public ValueTask DisposeAsync()
        {
            Dispose();
            return ValueTask.CompletedTask;
        }
    }
}

public sealed class WebStub(Func<Uri, (HttpStatusCode Status, string Type, byte[] Body)> reply) : HttpMessageHandler
{
    public static readonly IPAddress Public = IPAddress.Parse("203.0.113.10");

    public static WebStub ByPath(Func<string, (HttpStatusCode Status, string Type, byte[] Body)> reply) => new(u => reply(u.AbsolutePath));

    public static Func<string, CancellationToken, Task<IPAddress[]>> Dns(IReadOnlyDictionary<string, string[]>? hosts = null,
        IReadOnlyDictionary<string, Exception>? failing = null) =>
        (host, _) => failing?.GetValueOrDefault(host) is { } e ? Task.FromException<IPAddress[]>(e)
            : Task.FromResult(hosts?.GetValueOrDefault(host) is { } a ? a.Select(IPAddress.Parse).ToArray() : [Public]);

    public ConcurrentQueue<string> Requested { get; } = new();

    public ConcurrentQueue<Uri> RequestedUrls { get; } = new();

    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        Requested.Enqueue(request.RequestUri!.AbsolutePath);
        RequestedUrls.Enqueue(request.RequestUri);
        var (status, type, body) = reply(request.RequestUri);
        var response = new HttpResponseMessage(status) { RequestMessage = request, Content = new ByteArrayContent(body) };
        if (type.StartsWith("location:", StringComparison.Ordinal)) response.Headers.Location = new Uri(type["location:".Length..], UriKind.RelativeOrAbsolute);
        else response.Content.Headers.ContentType = System.Net.Http.Headers.MediaTypeHeaderValue.Parse(type);
        return Task.FromResult(response);
    }
}

public sealed class PlatformStub(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> reply) : HttpMessageHandler
{
    public PlatformStub(Func<HttpRequestMessage, HttpResponseMessage> reply) : this((r, _) => Task.FromResult(reply(r))) { }

    public List<(HttpRequestMessage Request, string Body)> Sent { get; } = [];

    public static PlatformStub Replying(HttpStatusCode status, string body = "", string mediaType = "application/json") =>
        new(_ => new HttpResponseMessage(status) { Content = new StringContent(body, System.Text.Encoding.UTF8, mediaType) });

    public static PlatformStub Document(DocumentId documentId, string document) => new(r => new HttpResponseMessage(HttpStatusCode.OK)
    {
        Content = r.Method == HttpMethod.Get
            ? new StringContent($$"""{"schemaVersion":2,"document":{{document}}}""", System.Text.Encoding.UTF8, "application/json")
            : new StringContent($$"""{"schemaVersion":2,"documentId":"{{documentId}}","document":{{document}}}""" + "\n" + """{"schemaVersion":2,"end":true,"complete":true,"pending":[]}""" + "\n",
                System.Text.Encoding.UTF8, GetDocumentsRequest.MediaType),
    });

    public static HttpClient Client(PlatformStub stub) => new(stub) { BaseAddress = new Uri("http://platform.test/") };

    public static bool KnownCode(string code, string kind) => Aml.Core.Cases.Codes.CodeCatalog.All.ContainsKey((kind, code));

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        Sent.Add((request, request.Content is null ? "" : await request.Content.ReadAsStringAsync(cancellationToken)));
        return await reply(request, cancellationToken);
    }
}

public static class PublicDocumentsTestExtensions
{
    public static Task<IReadOnlyList<Aml.Core.PublicTextReading.Documents.DocumentReceipt>> SubmitAsync(this Aml.Core.PublicTextReading.Documents.IPublicDocuments documents, IReadOnlyList<string> canonicalUrls, bool transient, CancellationToken ct) =>
        !transient ? documents.SubmitAsync(canonicalUrls, ct)
        : ((documents as LocalDocuments)?.Receiver ?? (Aml.Services.PublicTextReading.Documents.DocumentReceiver)documents).SubmitTransientAsync(canonicalUrls, ct);

    public static async Task<Aml.Core.PublicTextReading.Documents.DocumentReceipt> SubmitOneAsync(this Aml.Core.PublicTextReading.Documents.IPublicDocuments documents, string canonicalUrl, bool transient, CancellationToken ct) =>
        Assert.Single(await documents.SubmitAsync([canonicalUrl], transient, ct));

    public static async Task<Aml.Core.PublicTextReading.Documents.DocumentRecord> SubmittedDocumentAsync(this Aml.Core.PublicTextReading.Documents.IPublicDocuments documents, string canonicalUrl, bool transient, CancellationToken ct) =>
        (await documents.GetAsync((await documents.SubmitOneAsync(canonicalUrl, transient, ct)).DocumentId, ct))!;
}

public sealed class LocalDocuments(Aml.Services.Ports.IDocumentStore store, Func<Uri, CancellationToken, Task<Aml.Core.PublicTextReading.Documents.PageFetch>> fetch, TimeProvider clock,
    Aml.Core.PublicTextReading.NewsModels.Asking.INewsModel? newsModel = null, IEnumerable<Aml.Core.PublicTextReading.Stages.IStageReader>? stageReaders = null,
    Aml.Services.PublicTextReading.StageReaderObserver? observeStageReader = null, Aml.Services.PublicTextReading.StageCallObserver? observeStageCall = null,
    Aml.Core.PublicTextReading.Documents.IPageJudge? pageJudge = null, Aml.Services.PublicTextReading.PageJudgmentObserver? observeJudgment = null) : Aml.Core.PublicTextReading.Documents.IPublicDocuments
{
    public Aml.Services.PublicTextReading.Documents.DocumentReceiver Receiver { get; } = new(store, clock);

    public Aml.Services.PublicTextReading.Documents.PageFetcher Fetcher { get; } = new(store, new FakeWebPages(fetch),
        new Aml.Services.PublicTextReading.Documents.DocumentReader(clock, newsModel, stageReaders, observeStageReader, observeStageCall, pageJudge, observeJudgment), clock);

    public Task<IReadOnlyList<Aml.Core.PublicTextReading.Documents.DocumentReceipt>> SubmitAsync(IReadOnlyList<string> canonicalUrls, CancellationToken ct) =>
        Receiver.SubmitAsync(canonicalUrls, ct);

    public Task<Aml.Core.PublicTextReading.Documents.DocumentRecord?> GetAsync(DocumentId documentId, CancellationToken ct) => Receiver.GetAsync(documentId, ct);

    public async Task<Aml.Services.Ports.DocumentUnderJob> StoredAsync(DocumentId documentId, CancellationToken ct) => (await store.GetAsync(documentId, ct))!;

    public IAsyncEnumerable<Aml.Core.PublicTextReading.Documents.SettledDocument> GetAllAsync(IReadOnlyList<DocumentId> documentIds, TimeSpan wait, CancellationToken ct) =>
        Receiver.GetAllAsync(documentIds, wait, ct);

    public Task RunBoundAsync(CancellationToken ct) =>
        store.SubmittedAsync([], transient: true, clock.GetUtcNow(), clock.GetUtcNow() - Aml.Services.PublicTextReading.Documents.DocumentReceiver.TransientFor, ct);

    public Task FetchAsync(Aml.Services.PublicTextReading.Documents.PageJob job, JobId? jobId, bool lastAttempt, Func<Task> beforeWrite, CancellationToken ct, DateTimeOffset? deadline = null) =>
        Fetcher.FetchAsync(job, jobId!, lastAttempt, beforeWrite, ct, deadline);
}

public static class GoldenCaseFiles
{
    public static string Folder(string gc)
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !Directory.Exists(Path.Combine(dir.FullName, "samples", "golden"))) dir = dir.Parent;
        return Path.Combine(dir?.FullName ?? throw new DirectoryNotFoundException("samples/golden"), "samples", "golden", gc);
    }

    public static Dictionary<string, string> Read(string gc) =>
        Directory.GetFiles(GoldenCaseFiles.Folder(gc), "*.txt").ToDictionary(p => Path.GetFileName(p), File.ReadAllText);
}

public sealed class FlowMeasurements : IDisposable
{
    private static readonly AsyncLocal<FlowMeasurements[]?> Current = new();
    private readonly System.Diagnostics.Metrics.MeterListener _listener = new();
    private readonly System.Collections.Concurrent.ConcurrentQueue<(long Value, Dictionary<string, object?> Tags)> _seen = new();

    public FlowMeasurements(string instrument)
    {
        Current.Value = [.. Current.Value ?? [], this];
        _listener.InstrumentPublished = (i, l) => { if (i.Meter.Name == Services.Host.AmlTelemetry.Name && i.Name == instrument) l.EnableMeasurementEvents(i); };
        _listener.SetMeasurementEventCallback<long>((_, value, tags, _) =>
        {
            if (Current.Value?.Contains(this) != true) return;
            var copy = new Dictionary<string, object?>();
            foreach (var t in tags) copy[t.Key] = t.Value;
            _seen.Enqueue((value, copy));
        });
        _listener.Start();
    }

    public IReadOnlyList<(long Value, Dictionary<string, object?> Tags)> Seen => [.. _seen];

    public void Dispose() => _listener.Dispose();
}

public sealed class StoppedActivities : IDisposable
{
    private readonly ActivityListener _listener;
    private readonly ConcurrentQueue<Activity> _seen = new();

    public StoppedActivities(string? source, Func<Activity, bool>? keep = null)
    {
        _listener = new ActivityListener
        {
            ShouldListenTo = s => source is null || s.Name == source,
            Sample = (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.AllDataAndRecorded,
            ActivityStopped = a => { if (keep?.Invoke(a) != false) _seen.Enqueue(a); },
        };
        ActivitySource.AddActivityListener(_listener);
    }

    public IReadOnlyList<Activity> Seen => [.. _seen];

    public int Count => _seen.Count;

    public void Dispose() => _listener.Dispose();
}

public static class Wait
{
    public static async Task<T> UntilAsync<T>(Func<Task<T>> read, Func<T, bool> done, string what, CancellationToken ct)
    {
        var deadline = DateTime.UtcNow.AddSeconds(30);
        while (true)
        {
            var value = await read();
            if (done(value)) return value;
            if (DateTime.UtcNow > deadline) Assert.Fail($"Timed out waiting for {what}");
            await Task.Delay(20, ct);
        }
    }
}

public static class ThreadWork
{
    public static long Count => !OperatingSystem.IsWindows() ? Aml.Infra.SharedKernel.Html.ThreadTime.Now.Ticks
        : QueryThreadCycleTime(GetCurrentThread(), out var cycles) ? (long)cycles : throw new InvalidOperationException("QueryThreadCycleTime failed");

    [System.Runtime.InteropServices.DllImport("kernel32", SetLastError = true)]
    [System.Runtime.InteropServices.DefaultDllImportSearchPaths(System.Runtime.InteropServices.DllImportSearchPath.System32)]
    [return: System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.Bool)]
    private static extern bool QueryThreadCycleTime(IntPtr thread, out ulong cycles);

    [System.Runtime.InteropServices.DllImport("kernel32")]
    [System.Runtime.InteropServices.DefaultDllImportSearchPaths(System.Runtime.InteropServices.DllImportSearchPath.System32)]
    private static extern IntPtr GetCurrentThread();
}

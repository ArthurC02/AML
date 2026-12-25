using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net;
using Aml.Infra.Persistence;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Data.Sqlite;

namespace Aml.Tests;

/// <summary>
/// One SQLite file per test. The schema is migrated once into a template and copied, so a test pays for a file copy,
/// not for the migrations. Every test still gets its own file.
/// </summary>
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

    /// <summary>Closes this file's pooled connections so the file can be deleted.</summary>
    public void Dispose()
    {
        using (var c = new SqliteConnection(ConnectionString)) SqliteConnection.ClearPool(c);
        foreach (var suffix in new[] { "", "-wal", "-shm" }) File.Delete(Path + suffix);
    }
}

/// <summary>The API on its own database, shared by the tests of one class; the job worker polls every 20 ms; only warnings are logged.</summary>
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

/// <summary>A clock that moves only when the test says so. Its timers (a deadline's CancellationTokenSource) fire in Advance.</summary>
public sealed class ManualTimeProvider(DateTimeOffset start) : TimeProvider
{
    // One gate for every manual clock, living for the test process (an instance gate would make the clock disposable at each
    // of its many uses); held only for a few field reads and writes. Not re-entrant: nothing called while holding it takes it.
    private static readonly SemaphoreSlim Gate = new(1, 1);
    private readonly List<ManualTimer> _timers = [];
    private DateTimeOffset _now = start;

    public override DateTimeOffset GetUtcNow() { using var held = Hold(); return _now; }
    // The monotonic clock moves with Advance too (GetElapsedTime).
    public override long GetTimestamp() => GetUtcNow().UtcTicks;
    public override long TimestampFrequency => TimeSpan.TicksPerSecond;

    /// <summary>How many timers wait to fire: a test advances once the code under it has set its timer.</summary>
    public int TimersPending { get { using var held = Hold(); return _timers.Count; } }

    /// <summary>Whether a timer fires within <paramref name="span"/> from now: a host with timers of its own (job deadlines, a
    /// heartbeat) is advanced once the timer the test steps is set.</summary>
    public bool FiresWithin(TimeSpan span) { using var held = Hold(); return _timers.Any(t => t.Due <= _now + span); }

    public void Advance(TimeSpan by)
    {
        foreach (var t in Due(by)) t.Fire();
    }

    /// <summary>What <paramref name="running"/> comes to, a second passing at a time while it waits for no more than <paramref name="seconds"/>.</summary>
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

    // ponytail: one-shot only (all CancellationTokenSource(delay, clock) needs); a period is ignored.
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

        // False for a timer stopped (an infinite due time).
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

/// <summary>
/// The web from memory: each request gets the reply for its URL, and is recorded. A type "location:&lt;url&gt;" makes the
/// reply a redirect there. No request leaves the process.
/// </summary>
public sealed class WebStub(Func<Uri, (HttpStatusCode Status, string Type, byte[] Body)> reply) : HttpMessageHandler
{
    /// <summary>The address every host resolves to unless named: TEST-NET-3, a public documentation address.</summary>
    public static readonly IPAddress Public = IPAddress.Parse("203.0.113.10");

    public static WebStub ByPath(Func<string, (HttpStatusCode Status, string Type, byte[] Body)> reply) => new(u => reply(u.AbsolutePath));

    /// <summary>A resolver for the URL guard: the hosts given resolve to their addresses, every other host to <see cref="Public"/>;
    /// a host in <paramref name="failing"/> throws its exception, as the system DNS does for a name it cannot look up.</summary>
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

/// <summary>The public-data platform from memory, for its clients' tests: each request gets the reply given and is kept as
/// sent, its body read ("" with none). No request leaves the process.</summary>
public sealed class PlatformStub(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> reply) : HttpMessageHandler
{
    public PlatformStub(Func<HttpRequestMessage, HttpResponseMessage> reply) : this((r, _) => Task.FromResult(reply(r))) { }

    public List<(HttpRequestMessage Request, string Body)> Sent { get; } = [];

    public static PlatformStub Replying(HttpStatusCode status, string body = "", string mediaType = "application/json") =>
        new(_ => new HttpResponseMessage(status) { Content = new StringContent(body, System.Text.Encoding.UTF8, mediaType) });

    /// <summary>A platform with one page: getDocument's answer, and getDocuments' line of it and end.</summary>
    public static PlatformStub Page(PageId pageId, string document) => new(r => new HttpResponseMessage(HttpStatusCode.OK)
    {
        Content = r.Method == HttpMethod.Get
            ? new StringContent($$"""{"schemaVersion":2,"document":{{document}}}""", System.Text.Encoding.UTF8, "application/json")
            : new StringContent($$"""{"schemaVersion":2,"pageId":"{{pageId}}","document":{{document}}}""" + "\n" + """{"schemaVersion":2,"end":true,"complete":true,"pending":[]}""" + "\n",
                System.Text.Encoding.UTF8, GetDocumentsRequest.MediaType),
    });

    /// <summary>A client of <paramref name="stub"/> under the platform's root, as the hosts give one.</summary>
    public static HttpClient Client(PlatformStub stub) => new(stub) { BaseAddress = new Uri("http://platform.test/") };

    /// <summary>The bank's code catalog, as the bank host gives it to its clients.</summary>
    public static bool KnownCode(string code, string kind) => Aml.Core.Cases.Codes.CodeCatalog.All.ContainsKey((kind, code));

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        Sent.Add((request, request.Content is null ? "" : await request.Content.ReadAsStringAsync(cancellationToken)));
        return await reply(request, cancellationToken);
    }
}

public static class ReceivedPagesTestExtensions
{
    /// <summary>Test helper: as a submit by URL, or, transient, as the grounding search's.</summary>
    public static Task<IReadOnlyList<Aml.Core.PublicTextReading.Pages.PageReceipt>> SubmitAsync(this Aml.Core.PublicTextReading.Pages.IReceivedPages pages, IReadOnlyList<string> canonicalUrls, bool transient, CancellationToken ct) =>
        !transient ? pages.SubmitAsync(canonicalUrls, ct)
        : ((pages as LocalPages)?.Receiver ?? (Aml.Services.PublicTextReading.Pages.PageReceiver)pages).SubmitTransientAsync(canonicalUrls, ct);

    /// <summary>Test helper: one URL through the many-URL submit, its receipt.</summary>
    public static async Task<Aml.Core.PublicTextReading.Pages.PageReceipt> SubmitOneAsync(this Aml.Core.PublicTextReading.Pages.IReceivedPages pages, string canonicalUrl, bool transient, CancellationToken ct) =>
        Assert.Single(await pages.SubmitAsync([canonicalUrl], transient, ct));

    /// <summary>Test helper: one URL submitted, then its page as stored, read by the id its receipt names.</summary>
    public static async Task<Aml.Core.PublicTextReading.Pages.PageRecord> SubmittedPageAsync(this Aml.Core.PublicTextReading.Pages.IReceivedPages pages, string canonicalUrl, bool transient, CancellationToken ct) =>
        (await pages.GetAsync((await pages.SubmitOneAsync(canonicalUrl, transient, ct)).PageId, ct))!;
}

/// <summary>Test helper: the in-process page side over one store, its receiver and its fetcher composed as a host composes them.</summary>
public sealed class LocalPages(Aml.Services.Ports.IPageStore store, Func<Uri, CancellationToken, Task<Aml.Core.PublicTextReading.Pages.PageFetch>> fetch, TimeProvider clock,
    Aml.Core.PublicTextReading.NewsModels.Asking.INewsModel? newsModel = null, IEnumerable<Aml.Core.PublicTextReading.Stages.IStageReader>? stageReaders = null,
    Aml.Services.PublicTextReading.StageReaderObserver? observeStageReader = null, Aml.Services.PublicTextReading.StageCallObserver? observeStageCall = null,
    Aml.Core.PublicTextReading.Pages.IPageJudge? pageJudge = null, Aml.Services.PublicTextReading.PageJudgmentObserver? observeJudgment = null) : Aml.Core.PublicTextReading.Pages.IReceivedPages
{
    public Aml.Services.PublicTextReading.Pages.PageReceiver Receiver { get; } = new(store, clock);

    public Aml.Services.PublicTextReading.Pages.PageFetcher Fetcher { get; } = new(store, new FakePublicPages(fetch),
        new Aml.Services.PublicTextReading.Pages.PageReader(clock, newsModel, stageReaders, observeStageReader, observeStageCall, pageJudge, observeJudgment), clock);

    public Task<IReadOnlyList<Aml.Core.PublicTextReading.Pages.PageReceipt>> SubmitAsync(IReadOnlyList<string> canonicalUrls, CancellationToken ct) =>
        Receiver.SubmitAsync(canonicalUrls, ct);

    public Task<Aml.Core.PublicTextReading.Pages.PageRecord?> GetAsync(PageId pageId, CancellationToken ct) => Receiver.GetAsync(pageId, ct);

    /// <summary>The store's record of a stored page: the page with the fetch job and batch it is queued under.</summary>
    public async Task<Aml.Services.Ports.PageUnderJob> StoredAsync(PageId pageId, CancellationToken ct) => (await store.GetAsync(pageId, ct))!;

    public IAsyncEnumerable<Aml.Core.PublicTextReading.Pages.SettledPage> GetAllAsync(IReadOnlyList<PageId> pageIds, TimeSpan wait, CancellationToken ct) =>
        Receiver.GetAllAsync(pageIds, wait, ct);

    /// <summary>The transient bound as any submit runs it, with no page submitted.</summary>
    public Task RunBoundAsync(CancellationToken ct) =>
        store.SubmittedAsync([], transient: true, clock.GetUtcNow(), clock.GetUtcNow() - Aml.Services.PublicTextReading.Pages.PageReceiver.TransientFor, ct);

    public Task FetchAsync(Aml.Services.PublicTextReading.Pages.PageJob job, JobId? jobId, bool lastAttempt, Func<Task> beforeWrite, CancellationToken ct, DateTimeOffset? deadline = null) =>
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

    /// <summary>A Golden Case's .txt files by file name, as the upload API and the services take them.</summary>
    public static Dictionary<string, string> Read(string gc) =>
        Directory.GetFiles(GoldenCaseFiles.Folder(gc), "*.txt").ToDictionary(p => Path.GetFileName(p), File.ReadAllText);
}

/// <summary>
/// The measurements of one Aml counter made in the flow that created this (its execution context, which Task.Run and
/// awaits carry; a TestServer carries it only with PreserveExecutionContext). A MeterListener hears every test running in
/// the process, so each one keeps only the measurements whose caller's flow holds it: tests running at the same time never
/// count each other's.
/// </summary>
public sealed class FlowMeasurements : IDisposable
{
    private static readonly AsyncLocal<FlowMeasurements[]?> Current = new();
    private readonly System.Diagnostics.Metrics.MeterListener _listener = new();
    private readonly System.Collections.Concurrent.ConcurrentQueue<(long Value, Dictionary<string, object?> Tags)> _seen = new();

    public FlowMeasurements(string instrument)
    {
        Current.Value = [.. Current.Value ?? [], this]; // set in a constructor, a synchronous call: it stays in the caller's flow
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

    /// <summary>Each measurement: its value and its tags, in the order made.</summary>
    public IReadOnlyList<(long Value, Dictionary<string, object?> Tags)> Seen => [.. _seen];

    public void Dispose() => _listener.Dispose();
}

/// <summary>
/// The activities that stopped while this lives, of the source named (every source when null) and admitted by
/// keep. An ActivityListener hears every test running in the process, so other tests keep adding while one
/// reads: they go into a concurrent queue, and <see cref="Seen"/> is a copy. Its sampling also makes the source's
/// StartActivity return an activity, which a test needing only an ambient activity uses it for.
/// </summary>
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

    /// <summary>A copy of the activities kept so far, in the order they stopped.</summary>
    public IReadOnlyList<Activity> Seen => [.. _seen];

    public int Count => _seen.Count;

    public void Dispose() => _listener.Dispose();
}

public static class Wait
{
    /// <summary>Polls until <paramref name="done"/> holds; fails with <paramref name="what"/> instead of timing out silently.</summary>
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

/// <summary>
/// A count of the processor work the calling thread has done, for a ratio between two measures where the processor time
/// (<see cref="Aml.Infra.SharedKernel.Html.ThreadTime"/>) is too coarse (Windows charges it a scheduler tick, 15.6 ms, at a time): the
/// thread's cycles on Windows, its processor time in 100 ns units elsewhere. Only a ratio of two such counts means anything.
/// </summary>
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

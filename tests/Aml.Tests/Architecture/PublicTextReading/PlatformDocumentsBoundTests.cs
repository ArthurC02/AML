using System.Net;
using System.Text;
using Aml.Core.SharedKernel;
using Aml.Infra.PublicTextReading.Platform;

namespace Aml.Tests.Architecture.PublicTextReading;

/// <summary>
/// The bank side's client of readUrls and getDocuments (platform-contract.md): requests of at most 500 ids, the idle and the
/// overall bounds of the getDocuments read, its heartbeats, a wait asked, and the caller's cancellation. A job's longest page
/// wait and a Case's URLs against these bounds: Architecture/Cases/RequestedPagesWaitTests.
/// </summary>
[Architecture(typeof(PlatformDocuments))]
public class PlatformDocumentsBoundTests
{
    private const string Url = "https://news.example.test/case/7";
    private static readonly PageId PageId = PageId.Of(Url);
    private static readonly DateTimeOffset T0 = new(2026, 12, 5, 0, 0, 0, TimeSpan.Zero);

    /// <summary>A getDocuments page line: the page id and its document's JSON, or null.</summary>
    private static string Line(PageId pageId, string? document) => $$"""{"schemaVersion":2,"pageId":"{{pageId}}","document":{{document ?? "null"}}}""";

    /// <summary>The last line of a getDocuments answer, naming the ids still pending.</summary>
    private static string End(params string[] pending) =>
        $$"""{"schemaVersion":2,"end":true,"complete":{{(pending.Length == 0 ? "true" : "false")}},"pending":[{{string.Join(',', pending.Select(p => $"\"{p}\""))}}]}""";

    /// <summary>A getDocuments answer: the lines given, each ended by a line feed.</summary>
    private static HttpResponseMessage Streamed(params string[] lines) =>
        new(HttpStatusCode.OK) { Content = new StringContent(string.Concat(lines.Select(l => l + "\n")), Encoding.UTF8, GetDocumentsRequest.MediaType) };

    /// <summary>A readUrls answer: each entry a receipt's JSON wrapped as {receipt}.</summary>
    private static string Receipts(params string[] receipts) =>
        $$"""{"schemaVersion":2,"pages":[{{string.Join(',', receipts.Select(r => $$"""{"receipt":{{r}}}"""))}}]}""";

    private static PlatformDocuments Client(PlatformStub platform, Action<string, int?, TimeSpan>? observe = null) =>
        new(PlatformStub.Client(platform), TimeSpan.FromSeconds(120), new ManualTimeProvider(T0), PlatformStub.KnownCode, observe);

    // Many URLs are one request each 500 (ReadUrlsRequest.MaxUrls), the pages in the URLs' order; none is no request.
    [Theory]
    [InlineData(0, 0)]
    [InlineData(2, 1)]
    [InlineData(500, 1)]
    [InlineData(501, 2)]
    public async Task ReadUrls_sends_one_request_each_500_urls(int count, int requests)
    {
        string[] urls = [.. Enumerable.Range(1, count).Select(i => $"https://news.example.test/case/{i}")];
        var platform = new PlatformStub(r =>
        {
            var sent = System.Text.Json.JsonDocument.Parse(r.Content!.ReadAsStringAsync().GetAwaiter().GetResult()).RootElement.GetProperty("urls").EnumerateArray().Select(u => u.GetString()!);
            var body = Receipts([.. sent.Select(u => $$"""{"pageId":"{{PageId.Of(u)}}","url":"{{u}}","status":"PENDING","requestedAt":"2026-12-05T00:00:00+00:00"}""")]);
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(body, Encoding.UTF8, "application/json") };
        });

        var pages = await Client(platform).SubmitAsync(urls, transient: false, TestContext.Current.CancellationToken);

        Assert.Equal(urls, pages.Select(p => p.Url));
        Assert.Equal(requests, platform.Sent.Count);
    }

    private static PageId Id(int n) => PageId.Parse(n.ToString("x64", System.Globalization.CultureInfo.InvariantCulture));

    // Many pages are one request each 500 (GetDocumentsRequest.MaxPageIds), one after another; no page id is no request.
    [Theory]
    [InlineData(0, 0)]
    [InlineData(500, 1)]
    [InlineData(501, 2)]
    public async Task GetDocuments_sends_one_request_each_500_page_ids(int count, int requests)
    {
        var ct = TestContext.Current.CancellationToken;
        PageId[] ids = [.. Enumerable.Range(1, count).Select(Id)];
        var platform = new PlatformStub(r =>
        {
            var sent = System.Text.Json.JsonDocument.Parse(r.Content!.ReadAsStringAsync().GetAwaiter().GetResult()).RootElement.GetProperty("pageIds").EnumerateArray().Select(e => e.GetString()!);
            return Streamed([.. sent.Select(id => Line(PageId.Parse(id), null)), End()]);
        });

        var pages = await Client(platform).GetAllAsync(ids, TimeSpan.Zero, ct).ToListAsync(ct);

        Assert.Equal((count, requests), (pages.Count(p => p.Page is null), platform.Sent.Count));
    }

    /// <summary>A getDocuments answer whose lines the test writes one at a time; or, given a body, that body. Its reads are
    /// counted, so a test knows the client is waiting on its next line.</summary>
    private sealed class Lines : HttpMessageHandler
    {
        private readonly System.IO.Pipelines.Pipe _pipe = new();
        private readonly ReadCounting _body;

        public Lines(Stream? body = null) => _body = new ReadCounting(body ?? _pipe.Reader.AsStream());

        public int Reads => _body.Reads;
        public bool Disposed => _body.Disposed;

        public async Task WriteAsync(string line) => await _pipe.Writer.WriteAsync(Encoding.UTF8.GetBytes(line + "\n"));

        /// <summary>Returns once the client has asked for more than <paramref name="reads"/> reads: it waits on its next line.</summary>
        public Task<int> ReadingAsync(int reads, CancellationToken ct) => Wait.UntilAsync(() => Task.FromResult(Reads), n => n > reads, "the client to read its next line", ct);

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var content = new StreamContent(_body);
            content.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue(GetDocumentsRequest.MediaType);
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = content });
        }
    }

    /// <summary>A body counting its reads and telling whether it was disposed.</summary>
    private sealed class ReadCounting(Stream inner) : Stream
    {
        private int _reads;
        public int Reads => Volatile.Read(ref _reads);
        public bool Disposed { get; private set; }

        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            Interlocked.Increment(ref _reads);
            return inner.ReadAsync(buffer, cancellationToken);
        }

        public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken) => ReadAsync(buffer.AsMemory(offset, count), cancellationToken).AsTask();
        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
        public override void Flush() { }
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

        protected override void Dispose(bool disposing)
        {
            Disposed = true;
            if (disposing) inner.Dispose();
            base.Dispose(disposing);
        }
    }

    /// <summary>A body that never gives a byte, and fails with <paramref name="failure"/> once its read is cancelled: the
    /// transport failing as a bound passes.</summary>
    private sealed class FailsWhenCancelled(Func<Exception> failure) : Stream
    {
        public TaskCompletionSource Reading { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            Reading.TrySetResult();
            try
            {
                await Task.Delay(Timeout.Infinite, cancellationToken);
            }
            catch (OperationCanceledException)
            {
            }
            throw failure();
        }

        public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken) => ReadAsync(buffer.AsMemory(offset, count), cancellationToken).AsTask();
        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
        public override void Flush() { }
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }

    private static PlatformDocuments Client(HttpMessageHandler handler, ManualTimeProvider clock) =>
        new(new HttpClient(handler) { BaseAddress = new Uri("http://platform.test/") }, TimeSpan.FromSeconds(120), clock, PlatformStub.KnownCode);

    // The idle bound: no line for PlatformDocuments.IdleBound (30 s) from when the read of the next line starts ends the read
    // PLATFORM_UNAVAILABLE; a second short of it, the read waits on. With a wait asked (60 s) as without: the platform sends a
    // heartbeat while it waits, so a platform silent for 30 s during the wait is unavailable too.
    [Theory]
    [InlineData(0)]
    [InlineData(60)]
    public async Task No_line_for_the_idle_bound_is_unavailability(int waitSeconds)
    {
        var ct = TestContext.Current.CancellationToken;
        var clock = new ManualTimeProvider(T0);
        var lines = new Lines();
        await using var read = Client(lines, clock).GetAllAsync([PageId, Id(1)], TimeSpan.FromSeconds(waitSeconds), ct).GetAsyncEnumerator(ct);
        var first = read.MoveNextAsync().AsTask();
        await lines.WriteAsync(Line(PageId, null));
        Assert.True(await first);

        var reads = lines.Reads;
        var next = read.MoveNextAsync().AsTask();
        await lines.ReadingAsync(reads, ct);
        clock.Advance(PlatformDocuments.IdleBound - TimeSpan.FromSeconds(1));
        Assert.False(next.IsCompleted);
        clock.Advance(TimeSpan.FromSeconds(1));

        var e = await Assert.ThrowsAsync<PlatformUnavailableException>(() => next);
        Assert.Equal("The platform's answer was cut off or did not go on within its bounds.", e.Message);
    }

    // The time the caller spends on a page yielded is not counted: 60 s between taking one page and asking for the next,
    // twice the idle bound, and the next line is still read.
    [Fact]
    public async Task The_caller_s_time_on_a_page_does_not_count_against_the_idle_bound()
    {
        var ct = TestContext.Current.CancellationToken;
        var clock = new ManualTimeProvider(T0);
        var lines = new Lines();
        await using var read = Client(lines, clock).GetAllAsync([PageId, Id(1)], TimeSpan.Zero, ct).GetAsyncEnumerator(ct);
        var first = read.MoveNextAsync().AsTask();
        await lines.WriteAsync(Line(PageId, null));
        Assert.True(await first);

        clock.Advance(TimeSpan.FromSeconds(60));
        await lines.WriteAsync(Line(Id(1), null));
        await lines.WriteAsync(End());

        Assert.True(await read.MoveNextAsync());
        Assert.Equal(Id(1), read.Current.PageId);
        Assert.False(await read.MoveNextAsync());
    }

    // Heartbeat lines are accepted, yield nothing, and re-arm the idle bound: a page, heartbeats at 25 s and 50 s, the next
    // page at 75 s (75 s after the first, never 30 s without a line) is yielded next.
    [Fact]
    public async Task Heartbeats_yield_nothing_and_keep_the_read_alive()
    {
        var ct = TestContext.Current.CancellationToken;
        var clock = new ManualTimeProvider(T0);
        var lines = new Lines();
        await using var read = Client(lines, clock).GetAllAsync([PageId, Id(1)], TimeSpan.FromSeconds(120), ct).GetAsyncEnumerator(ct);
        var first = read.MoveNextAsync().AsTask();
        await lines.WriteAsync(Line(PageId, null));
        Assert.True(await first);

        var reads = lines.Reads;
        var next = read.MoveNextAsync().AsTask();
        for (var beat = 0; beat < 2; beat++)
        {
            await lines.ReadingAsync(reads, ct);
            clock.Advance(TimeSpan.FromSeconds(25));
            reads = lines.Reads;
            await lines.WriteAsync($$"""{"schemaVersion":2,"waiting":["{{Id(1)}}"]}""");
        }
        await lines.ReadingAsync(reads, ct);
        clock.Advance(TimeSpan.FromSeconds(25));
        Assert.False(next.IsCompleted);
        await lines.WriteAsync(Line(Id(1), null));

        Assert.True(await next);
        Assert.Equal(Id(1), read.Current.PageId);
    }

    // The overall bound: the wait asked (10 s) plus Platform:TimeoutSeconds (120 s). Lines every 25 s keep the idle bound
    // from passing; at 130 s the read ends PLATFORM_UNAVAILABLE, a second before it it waits on.
    [Fact]
    public async Task The_whole_read_ends_at_the_wait_plus_the_timeout()
    {
        var ct = TestContext.Current.CancellationToken;
        var clock = new ManualTimeProvider(T0);
        var lines = new Lines();
        await using var read = Client(lines, clock).GetAllAsync([.. Enumerable.Range(1, 7).Select(Id)], TimeSpan.FromSeconds(10), ct).GetAsyncEnumerator(ct);
        for (var n = 1; n <= 6; n++)
        {
            if (n > 1) clock.Advance(TimeSpan.FromSeconds(25));
            var line = read.MoveNextAsync().AsTask();
            await lines.WriteAsync(Line(Id(n), null));
            Assert.True(await line);
        }

        var reads = lines.Reads;
        var next = read.MoveNextAsync().AsTask();
        await lines.ReadingAsync(reads, ct);
        clock.Advance(TimeSpan.FromSeconds(4)); // 129 s
        Assert.False(next.IsCompleted);
        clock.Advance(TimeSpan.FromSeconds(1));

        await Assert.ThrowsAsync<PlatformUnavailableException>(() => next);
    }

    // A caller that stops early disposes the answer: the body is closed.
    [Fact]
    public async Task A_caller_that_stops_early_closes_the_answer()
    {
        var ct = TestContext.Current.CancellationToken;
        var lines = new Lines();
        await lines.WriteAsync(Line(PageId, null));

        await foreach (var page in Client(lines, new ManualTimeProvider(T0)).GetAllAsync([PageId, Id(1)], TimeSpan.Zero, ct))
            break;

        Assert.True(lines.Disposed);
    }

    // A wait is asked for one request: more page ids than the port takes with a wait (IReceivedPages.MaxWaitedPageIds) is the
    // caller's error, refused before anything is sent; with no wait they are sent in requests of 500. A wait that is not whole
    // seconds is refused too, never dropped to the whole seconds below it.
    [Theory]
    [InlineData(500, 30, 1)]
    [InlineData(501, 30, -1)]
    [InlineData(501, 0, 2)]
    [InlineData(1, 1.5, -1)]
    [InlineData(1, 0.5, -1)]
    public async Task A_wait_is_asked_for_at_most_500_page_ids_in_whole_seconds(int count, double waitSeconds, int requests)
    {
        var ct = TestContext.Current.CancellationToken;
        var platform = new PlatformStub(r =>
        {
            var sent = System.Text.Json.JsonDocument.Parse(r.Content!.ReadAsStringAsync().GetAwaiter().GetResult()).RootElement.GetProperty("pageIds").EnumerateArray().Select(e => e.GetString()!);
            return Streamed([.. sent.Select(id => Line(PageId.Parse(id), null)), End()]);
        });
        var reading = Client(platform).GetAllAsync([.. Enumerable.Range(1, count).Select(Id)], TimeSpan.FromSeconds(waitSeconds), ct).ToListAsync(ct).AsTask();

        if (requests < 0) await Assert.ThrowsAsync<ArgumentException>(() => reading);
        else Assert.Equal(count, (await reading).Count);
        Assert.Equal(Math.Max(requests, 0), platform.Sent.Count);
    }

    // A transport failure arriving as a bound passes (the body's read failing rather than cancelled) is unavailability too.
    [Theory]
    [InlineData(typeof(IOException))]
    [InlineData(typeof(HttpRequestException))]
    public async Task A_transport_failure_as_a_bound_passes_is_unavailability(Type failure)
    {
        var ct = TestContext.Current.CancellationToken;
        var clock = new ManualTimeProvider(T0);
        var body = new FailsWhenCancelled(() => (Exception)Activator.CreateInstance(failure, "the connection was reset")!);
        await using var read = Client(new Lines(body), clock).GetAllAsync([PageId], TimeSpan.Zero, ct).GetAsyncEnumerator(ct);

        var next = read.MoveNextAsync().AsTask();
        await body.Reading.Task.WaitAsync(ct);
        clock.Advance(PlatformDocuments.IdleBound);

        var e = await Assert.ThrowsAsync<PlatformUnavailableException>(() => next);
        Assert.IsType(failure, e.InnerException);
    }

    // The caller's own cancellation passes as itself, not as the platform unavailable.
    [Fact]
    public async Task The_caller_s_cancellation_passes_as_itself()
    {
        using var cancel = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        var lines = new Lines();
        await using var read = Client(lines, new ManualTimeProvider(T0)).GetAllAsync([PageId], TimeSpan.Zero, cancel.Token).GetAsyncEnumerator(cancel.Token);

        var next = read.MoveNextAsync().AsTask();
        await cancel.CancelAsync();

        var e = await Assert.ThrowsAnyAsync<OperationCanceledException>(() => next);
        Assert.IsNotType<PlatformUnavailableException>(e);
    }
}

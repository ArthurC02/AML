using System.Net;
using System.Text;
using Aml.Core.PublicTextReading.Pages;
using Aml.Infra.PublicTextReading.Platform;

namespace Aml.Tests.Architecture.PublicTextReading;

/// <summary>
/// The bank side's client of getDocuments (platform-contract.md) as a stream: each page yielded as its line arrives, the
/// client waiting on the next line in between. The lines are written one at a time through a pipe.
/// </summary>
[Architecture(typeof(PlatformDocuments))]
public class PlatformDocumentsStreamTests
{
    private const string Url = "https://news.example.test/case/7";
    private static readonly PageId PageId = PageId.Of(Url);
    private static readonly DateTimeOffset T0 = new(2026, 12, 5, 0, 0, 0, TimeSpan.Zero);

    private const string Person = """{"profileKey":"WEB:{id}-1","name":"張文華","forms":["張文華"],"roles":["被告"],"mentions":[{"at":2,"length":3}],"identifiers":[],"statedBirthDates":[],"stage":"INDICTED","stageReasonCodes":[],"events":[],"readBy":"RULE_READ"}""";

    private static string ReadPage(string? id = null) =>
        """{"pageId":"{id}","url":"https://news.example.test/case/7","status":"READ","requestedAt":"2026-12-05T00:00:00+00:00","fetchedAt":"2026-12-05T00:00:00+00:00","contentHash":"{hash}","text":"被告張文華涉嫌詐欺，遭起訴。","persons":[{person}],"otherEvents":[],"publishedOn":{"year":2026,"month":12,"day":4},"publishedOnSource":"METADATA"}"""
            .Replace("{person}", Person, StringComparison.Ordinal).Replace("{id}", id ?? PageId.ToString(), StringComparison.Ordinal).Replace("{hash}", Hash, StringComparison.Ordinal);

    private static readonly string Hash = new('a', 64);

    /// <summary>A getDocuments page line: the page id and its document's JSON, or null.</summary>
    private static string Line(PageId pageId, string? document) => $$"""{"schemaVersion":2,"pageId":"{{pageId}}","document":{{document ?? "null"}}}""";

    /// <summary>The last line of a getDocuments answer, naming the ids still pending.</summary>
    private static string End(params string[] pending) =>
        $$"""{"schemaVersion":2,"end":true,"complete":{{(pending.Length == 0 ? "true" : "false")}},"pending":[{{string.Join(',', pending.Select(p => $"\"{p}\""))}}]}""";

    private static PageId Id(int n) => PageId.Parse(n.ToString("x64", System.Globalization.CultureInfo.InvariantCulture));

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

    private static PlatformDocuments Client(HttpMessageHandler handler, ManualTimeProvider clock) =>
        new(new HttpClient(handler) { BaseAddress = new Uri("http://platform.test/") }, TimeSpan.FromSeconds(120), clock, PlatformStub.KnownCode);

    // Each page is yielded as its line arrives, before the next is written; the last line ends the read.
    [Fact]
    public async Task Pages_are_yielded_as_their_lines_arrive()
    {
        var ct = TestContext.Current.CancellationToken;
        var lines = new Lines();
        await using var read = Client(lines, new ManualTimeProvider(T0)).GetAllAsync([PageId, Id(1)], TimeSpan.Zero, ct).GetAsyncEnumerator(ct);

        var first = read.MoveNextAsync().AsTask();
        await lines.WriteAsync(Line(PageId, ReadPage()));
        Assert.True(await first);
        Assert.Equal(PageStatus.Read, read.Current.Page!.Status);
        var reads = lines.Reads;
        var second = read.MoveNextAsync().AsTask();
        await lines.ReadingAsync(reads, ct);
        Assert.False(second.IsCompleted); // reading, and nothing to read yet
        await lines.WriteAsync(Line(Id(1), null));
        Assert.True(await second);
        Assert.Equal((Id(1), (PageRecord?)null), (read.Current.PageId, read.Current.Page));
        var end = read.MoveNextAsync().AsTask();
        await lines.WriteAsync(End());
        Assert.False(await end);
    }
}

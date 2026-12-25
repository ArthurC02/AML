extern alias platform;
using System.Collections.Concurrent;
using System.Text;
using System.Threading.Channels;
using Aml.Core.PublicTextReading.Pages;
using platform::Aml.Platform.PublicTextReading;

namespace Aml.Tests.Architecture.PublicTextReading;

/// <summary>
/// The getDocuments answer as the platform writes it (platform-contract.md, getDocuments; <see cref="DocumentLines"/>): a line
/// a page as the enumeration yields it, a heartbeat after every <see cref="GetDocumentsRequest.HeartbeatInterval"/> without a line,
/// the last line naming the ids never yielded; a failure or a cancellation ends the stream without its last line. The clock is
/// a <see cref="ManualTimeProvider"/>.
/// </summary>
[Architecture(typeof(DocumentLines))]
public class DocumentLinesTests
{
    private static readonly DateTimeOffset T0 = new(2026, 12, 5, 0, 0, 0, TimeSpan.Zero);
    private static readonly string A = new('a', 64), B = new('b', 64);

    /// <summary>A body keeping what was written; only whole lines are read back.</summary>
    private sealed class Sink : Stream
    {
        private readonly ConcurrentQueue<string> _text = new();

        public string[] Lines
        {
            get
            {
                var text = string.Concat(_text);
                return text[..(text.LastIndexOf('\n') + 1)].Split('\n', StringSplitOptions.RemoveEmptyEntries);
            }
        }

        public override void Write(byte[] buffer, int offset, int count) => _text.Enqueue(Encoding.UTF8.GetString(buffer, offset, count));

        public override ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default)
        {
            _text.Enqueue(Encoding.UTF8.GetString(buffer.Span));
            return ValueTask.CompletedTask;
        }

        public override Task WriteAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken)
        {
            Write(buffer, offset, count);
            return Task.CompletedTask;
        }

        public override void Flush() { }
        public override Task FlushAsync(CancellationToken cancellationToken) => Task.CompletedTask;
        public override bool CanRead => false;
        public override bool CanSeek => false;
        public override bool CanWrite => true;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
    }

    private static Task<string[]> LinesAsync(Sink sink, int count, CancellationToken ct) =>
        Wait.UntilAsync(() => Task.FromResult(sink.Lines), l => l.Length >= count, $"{count} lines to be written", ct);

    // Once the timer of the next heartbeat is set, the clock moves by the given time.
    private static async Task AdvanceAsync(ManualTimeProvider clock, TimeSpan by, CancellationToken ct)
    {
        await Wait.UntilAsync(() => Task.FromResult(clock.TimersPending), n => n > 0, "the heartbeat's timer", ct);
        clock.Advance(by);
    }

    private static string Page(string id) => $$"""{"schemaVersion":2,"pageId":"{{id}}","document":null}""";

    private static SettledPage None(string id) => new(PageId.Parse(id), null);

    // An id of another shape, which no page has, is answered first and as asked, never pending; then the pages as they come.
    [Fact]
    public async Task An_id_of_another_shape_is_answered_first_as_asked()
    {
        var ct = TestContext.Current.CancellationToken;
        var pages = Channel.CreateUnbounded<SettledPage>();
        var sink = new Sink();
        await pages.Writer.WriteAsync(None(A), ct);
        pages.Writer.Complete();

        await DocumentLines.WriteAsync(sink, [A, "QZMARK7", ""], pages.Reader.ReadAllAsync(ct), new ManualTimeProvider(T0), ct);

        Assert.Equal([Page("QZMARK7"), Page(""), Page(A), """{"schemaVersion":2,"end":true,"complete":true,"pending":[]}"""], sink.Lines);
    }

    // A page at once, then nothing: a heartbeat at 10 s and at 20 s naming the id not yet answered (none at 19 s), then the
    // second page as it comes and the last line with none pending.
    [Fact]
    public async Task A_heartbeat_is_written_every_interval_without_a_line()
    {
        var ct = TestContext.Current.CancellationToken;
        var clock = new ManualTimeProvider(T0);
        var pages = Channel.CreateUnbounded<SettledPage>();
        var sink = new Sink();
        await pages.Writer.WriteAsync(None(A), ct);

        var writing = DocumentLines.WriteAsync(sink, [A, B], pages.Reader.ReadAllAsync(ct), clock, ct);
        await LinesAsync(sink, 1, ct);
        await AdvanceAsync(clock, GetDocumentsRequest.HeartbeatInterval, ct);
        await LinesAsync(sink, 2, ct);
        await AdvanceAsync(clock, GetDocumentsRequest.HeartbeatInterval - TimeSpan.FromSeconds(1), ct);
        Assert.Equal(2, sink.Lines.Length);
        clock.Advance(TimeSpan.FromSeconds(1));
        await LinesAsync(sink, 3, ct);
        await pages.Writer.WriteAsync(None(B), ct);
        pages.Writer.Complete();
        await writing;

        string waiting = $$"""{"schemaVersion":2,"waiting":["{{B}}"]}""";
        Assert.Equal([Page(A), waiting, waiting, Page(B), """{"schemaVersion":2,"end":true,"complete":true,"pending":[]}"""], sink.Lines);
    }

    // The enumeration ending with an id never yielded: the last line names it pending, each distinct id once, and is not complete.
    [Fact]
    public async Task The_last_line_names_the_ids_never_yielded()
    {
        var ct = TestContext.Current.CancellationToken;
        var pages = Channel.CreateUnbounded<SettledPage>();
        var sink = new Sink();
        await pages.Writer.WriteAsync(None(A), ct);
        pages.Writer.Complete();

        await DocumentLines.WriteAsync(sink, [A, B, B], pages.Reader.ReadAllAsync(ct), new ManualTimeProvider(T0), ct);

        Assert.Equal([Page(A), $$"""{"schemaVersion":2,"end":true,"complete":false,"pending":["{{B}}"]}"""], sink.Lines);
    }

    /// <summary>A body whose every write fails, as a connection gone without the request's abort.</summary>
    private sealed class Broken : Stream
    {
        public override void Write(byte[] buffer, int offset, int count) => throw new IOException("the connection broke");
        public override ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default) => throw new IOException("the connection broke");
        public override Task WriteAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken) => throw new IOException("the connection broke");
        public override void Flush() { }
        public override bool CanRead => false;
        public override bool CanSeek => false;
        public override bool CanWrite => true;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
    }

    // No page yet, as PageReceiver waits: a delay on the clock until a 300 s wait is over.
    private static async IAsyncEnumerable<SettledPage> Waiting(TimeProvider clock, [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken ct = default)
    {
        await Task.Delay(TimeSpan.FromSeconds(300), clock, ct);
        yield break;
    }

    // A write failing while the enumeration waits (the heartbeat's, at 10 s) ends the writing at once: the enumeration is
    // cancelled, not left to run out its 300 s wait, and the clock is not moved again. The real-time bound below only turns
    // a hang into a failure; it is no part of what is shown.
    [Fact]
    public async Task A_failed_write_during_the_wait_ends_the_writing_at_once()
    {
        var ct = TestContext.Current.CancellationToken;
        var clock = new ManualTimeProvider(T0);

        // ct is the test's, never cancelled here: only the writer's own cancellation can end the enumeration's wait.
        var writing = DocumentLines.WriteAsync(new Broken(), [A], Waiting(clock, ct), clock, ct);
        await Wait.UntilAsync(() => Task.FromResult(clock.TimersPending), n => n >= 2, "the wait's and the heartbeat's timers", ct);
        clock.Advance(GetDocumentsRequest.HeartbeatInterval);

        await Assert.ThrowsAsync<IOException>(() => writing.WaitAsync(TimeSpan.FromSeconds(10), ct));
    }

    // A failure of the enumeration, or the caller's cancellation (a client gone), ends the stream without its last line.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_failure_or_a_cancellation_ends_the_stream_without_its_last_line(bool cancelled)
    {
        using var cancel = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        var pages = Channel.CreateUnbounded<SettledPage>();
        var sink = new Sink();
        await pages.Writer.WriteAsync(None(A), cancel.Token);

        var writing = DocumentLines.WriteAsync(sink, [A, B], pages.Reader.ReadAllAsync(cancel.Token), new ManualTimeProvider(T0), cancel.Token);
        await LinesAsync(sink, 1, TestContext.Current.CancellationToken);
        if (cancelled) await cancel.CancelAsync();
        else pages.Writer.Complete(new InvalidOperationException("the store failed"));

        var e = await Assert.ThrowsAnyAsync<Exception>(() => writing);
        Assert.Equal(cancelled, e is OperationCanceledException);
        Assert.Equal([Page(A)], sink.Lines);
    }
}

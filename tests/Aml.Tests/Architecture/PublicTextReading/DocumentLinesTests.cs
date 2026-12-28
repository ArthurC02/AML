extern alias platform;
using System.Collections.Concurrent;
using System.Text;
using System.Threading.Channels;
using Aml.Core.PublicTextReading.Documents;
using platform::Aml.Platform.PublicTextReading;

namespace Aml.Tests.Architecture.PublicTextReading;

[Architecture(typeof(DocumentLines))]
public class DocumentLinesTests
{
    private static readonly DateTimeOffset T0 = new(2026, 12, 5, 0, 0, 0, TimeSpan.Zero);
    private static readonly string A = new('a', 64), B = new('b', 64);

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

    private static async Task AdvanceAsync(ManualTimeProvider clock, TimeSpan by, CancellationToken ct)
    {
        await Wait.UntilAsync(() => Task.FromResult(clock.TimersPending), n => n > 0, "the heartbeat's timer", ct);
        clock.Advance(by);
    }

    private static string Document(string id) => $$"""{"schemaVersion":2,"documentId":"{{id}}","document":null}""";

    private static SettledDocument None(string id) => new(DocumentId.Parse(id), null);

    [Fact]
    public async Task An_id_of_another_shape_is_answered_first_as_asked()
    {
        var ct = TestContext.Current.CancellationToken;
        var documents = Channel.CreateUnbounded<SettledDocument>();
        var sink = new Sink();
        await documents.Writer.WriteAsync(None(A), ct);
        documents.Writer.Complete();

        await new DocumentLines(sink, new ManualTimeProvider(T0)).WriteAsync([A, "QZMARK7", ""], documents.Reader.ReadAllAsync(ct), ct);

        Assert.Equal([Document("QZMARK7"), Document(""), Document(A), """{"schemaVersion":2,"end":true,"complete":true,"pending":[]}"""], sink.Lines);
    }

    [Fact]
    public async Task A_heartbeat_is_written_every_interval_without_a_line()
    {
        var ct = TestContext.Current.CancellationToken;
        var clock = new ManualTimeProvider(T0);
        var documents = Channel.CreateUnbounded<SettledDocument>();
        var sink = new Sink();
        await documents.Writer.WriteAsync(None(A), ct);

        var writing = new DocumentLines(sink, clock).WriteAsync([A, B], documents.Reader.ReadAllAsync(ct), ct);
        await LinesAsync(sink, 1, ct);
        await AdvanceAsync(clock, GetDocumentsRequest.HeartbeatInterval, ct);
        await LinesAsync(sink, 2, ct);
        await AdvanceAsync(clock, GetDocumentsRequest.HeartbeatInterval - TimeSpan.FromSeconds(1), ct);
        Assert.Equal(2, sink.Lines.Length);
        clock.Advance(TimeSpan.FromSeconds(1));
        await LinesAsync(sink, 3, ct);
        await documents.Writer.WriteAsync(None(B), ct);
        documents.Writer.Complete();
        await writing;

        string waiting = $$"""{"schemaVersion":2,"waiting":["{{B}}"]}""";
        Assert.Equal([Document(A), waiting, waiting, Document(B), """{"schemaVersion":2,"end":true,"complete":true,"pending":[]}"""], sink.Lines);
    }

    [Fact]
    public async Task The_last_line_names_the_ids_never_yielded()
    {
        var ct = TestContext.Current.CancellationToken;
        var documents = Channel.CreateUnbounded<SettledDocument>();
        var sink = new Sink();
        await documents.Writer.WriteAsync(None(A), ct);
        documents.Writer.Complete();

        await new DocumentLines(sink, new ManualTimeProvider(T0)).WriteAsync([A, B, B], documents.Reader.ReadAllAsync(ct), ct);

        Assert.Equal([Document(A), $$"""{"schemaVersion":2,"end":true,"complete":false,"pending":["{{B}}"]}"""], sink.Lines);
    }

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

    private static async IAsyncEnumerable<SettledDocument> Waiting(TimeProvider clock, [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken ct = default)
    {
        await Task.Delay(TimeSpan.FromSeconds(300), clock, ct);
        yield break;
    }

    [Fact]
    public async Task A_failed_write_during_the_wait_ends_the_writing_at_once()
    {
        var ct = TestContext.Current.CancellationToken;
        var clock = new ManualTimeProvider(T0);

        var writing = new DocumentLines(new Broken(), clock).WriteAsync([A], Waiting(clock, ct), ct);
        await Wait.UntilAsync(() => Task.FromResult(clock.TimersPending), n => n >= 2, "the wait's and the heartbeat's timers", ct);
        clock.Advance(GetDocumentsRequest.HeartbeatInterval);

        await Assert.ThrowsAsync<IOException>(() => writing.WaitAsync(TimeSpan.FromSeconds(10), ct));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_failure_or_a_cancellation_ends_the_stream_without_its_last_line(bool cancelled)
    {
        using var cancel = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        var documents = Channel.CreateUnbounded<SettledDocument>();
        var sink = new Sink();
        await documents.Writer.WriteAsync(None(A), cancel.Token);

        var writing = new DocumentLines(sink, new ManualTimeProvider(T0)).WriteAsync([A, B], documents.Reader.ReadAllAsync(cancel.Token), cancel.Token);
        await LinesAsync(sink, 1, TestContext.Current.CancellationToken);
        if (cancelled) await cancel.CancelAsync();
        else documents.Writer.Complete(new InvalidOperationException("the store failed"));

        var e = await Assert.ThrowsAnyAsync<Exception>(() => writing);
        Assert.Equal(cancelled, e is OperationCanceledException);
        Assert.Equal([Document(A)], sink.Lines);
    }
}

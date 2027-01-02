using System.IO.Pipelines;
using System.Net;
using System.Net.Http.Headers;
using System.Text;

namespace Aml.Tests.Resilience.PublicTextReading;

internal sealed class LineStream : ReadOnlyStream
{
    private readonly Pipe _pipe = new();
    private readonly Stream _inner;
    private int _reads;

    public LineStream() => _inner = _pipe.Reader.AsStream();

    public int Reads => Volatile.Read(ref _reads);
    public bool Disposed { get; private set; }

    public async Task WriteAsync(string line) => await _pipe.Writer.WriteAsync(Encoding.UTF8.GetBytes(line + "\n"));

    public Task<int> ReadingAsync(int reads, CancellationToken ct) => Wait.UntilAsync(() => Task.FromResult(Reads), n => n > reads, "the client to read its next line", ct);

    public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
    {
        Interlocked.Increment(ref _reads);
        return _inner.ReadAsync(buffer, cancellationToken);
    }

    protected override void Dispose(bool disposing)
    {
        Disposed = true;
        if (disposing) _inner.Dispose();
        base.Dispose(disposing);
    }
}

internal sealed class StreamedAnswer(Stream body) : HttpMessageHandler
{
    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var content = new StreamContent(body);
        content.Headers.ContentType = new MediaTypeHeaderValue(GetDocumentsRequest.MediaType);
        return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = content });
    }
}

using System.Collections.Concurrent;
using System.Net;
using Aml.Infra.PublicTextReading.Web.Fetch;

namespace Aml.Tests.Architecture.PublicTextReading;

internal sealed class HeldSites(Func<Uri, (HttpStatusCode Status, string Type, string Body)?> reply) : HttpMessageHandler
{
    private readonly ConcurrentDictionary<string, TaskCompletionSource> _arrived = new();
    private readonly ConcurrentDictionary<string, TaskCompletionSource<(HttpStatusCode, string, string)>> _held = new();
    private readonly ConcurrentQueue<string> _requested = new();

    public static (HttpStatusCode, string, string)? Default(Uri u) => u.AbsolutePath switch
    {
        "/robots.txt" => (HttpStatusCode.NotFound, "text/plain", ""),
        var p when p.StartsWith("/held", StringComparison.Ordinal) => null,
        _ => (HttpStatusCode.OK, "text/html", "<p>x</p>"),
    };

    public IReadOnlyList<string> Requested => [.. _requested];

    public Task Arrived(string url) => Signal(url).Task;

    public bool HasArrived(string url) => Signal(url).Task.IsCompleted;

    public void Release(string url, HttpStatusCode status = HttpStatusCode.OK, string type = "text/html", string body = "<p>x</p>") =>
        Held(url).SetResult((status, type, body));

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var url = request.RequestUri!.AbsoluteUri;
        _requested.Enqueue(url);
        Signal(url).TrySetResult();
        var (status, type, body) = reply(request.RequestUri) ?? await Held(url).Task.WaitAsync(cancellationToken);
        var response = new HttpResponseMessage(status) { RequestMessage = request, Content = new StringContent(body) };
        if (type.StartsWith("location:", StringComparison.Ordinal)) response.Headers.Location = new Uri(type["location:".Length..]);
        else response.Content.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue(type);
        return response;
    }

    private TaskCompletionSource Signal(string url) => _arrived.GetOrAdd(url, _ => new(TaskCreationOptions.RunContinuationsAsynchronously));

    private TaskCompletionSource<(HttpStatusCode, string, string)> Held(string url) =>
        _held.GetOrAdd(url, _ => new(TaskCreationOptions.RunContinuationsAsynchronously));
}

internal sealed class SiteClock : TimeProvider
{
    private readonly ManualTimeProvider _inner = new(new(2026, 11, 28, 0, 0, 0, TimeSpan.Zero));

    public SemaphoreSlim Timers { get; } = new(0);

    public override DateTimeOffset GetUtcNow() => _inner.GetUtcNow();
    public override long GetTimestamp() => _inner.GetTimestamp();
    public override long TimestampFrequency => _inner.TimestampFrequency;
    public void Advance(TimeSpan by) => _inner.Advance(by);

    public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
    {
        var timer = _inner.CreateTimer(callback, state, dueTime, period);
        if (dueTime != PoliteFetcher.RequestTimeout) Timers.Release();
        return timer;
    }
}

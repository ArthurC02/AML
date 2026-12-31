using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Headers;
using System.Text;

namespace Aml.Tests;

public sealed class WebStub(Func<Uri, (HttpStatusCode Status, string Type, byte[] Body)> reply) : HttpMessageHandler
{
    public static readonly IPAddress Public = IPAddress.Parse("203.0.113.10");

    public static WebStub ByPath(Func<string, (HttpStatusCode Status, string Type, byte[] Body)> reply) => new(u => reply(u.AbsolutePath));

    public static WebStub Site(Func<Uri, (HttpStatusCode Status, string Type, byte[] Body)?> page) => new(u =>
        u.AbsolutePath == "/robots.txt" ? NoRobots : page(u) ?? (HttpStatusCode.NotFound, "text/html", []));

    public static WebStub Site(IReadOnlyDictionary<string, string> htmlByUrl) => Site(u => htmlByUrl.TryGetValue(u.AbsoluteUri, out var html) ? Html(html) : null);

    public static (HttpStatusCode Status, string Type, byte[] Body) NoRobots => (HttpStatusCode.NotFound, "text/plain", []);

    public static (HttpStatusCode Status, string Type, byte[] Body) Html(string html) => (HttpStatusCode.OK, "text/html", Encoding.UTF8.GetBytes(html));

    public static Func<string, CancellationToken, Task<IPAddress[]>> Dns(IReadOnlyDictionary<string, string[]>? hosts = null,
        IReadOnlyDictionary<string, Exception>? failing = null) => (host, _) =>
        {
            if (failing?.GetValueOrDefault(host) is { } e) return Task.FromException<IPAddress[]>(e);
            return Task.FromResult(hosts?.GetValueOrDefault(host) is { } a ? a.Select(IPAddress.Parse).ToArray() : [Public]);
        };

    public ConcurrentQueue<string> Requested { get; } = new();

    public ConcurrentQueue<Uri> RequestedUrls { get; } = new();

    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        Requested.Enqueue(request.RequestUri!.AbsolutePath);
        RequestedUrls.Enqueue(request.RequestUri);
        var (status, type, body) = reply(request.RequestUri);
        var response = new HttpResponseMessage(status) { RequestMessage = request, Content = new ByteArrayContent(body) };
        if (type.StartsWith("location:", StringComparison.Ordinal)) response.Headers.Location = new Uri(type["location:".Length..], UriKind.RelativeOrAbsolute);
        else response.Content.Headers.ContentType = MediaTypeHeaderValue.Parse(type);
        return Task.FromResult(response);
    }
}

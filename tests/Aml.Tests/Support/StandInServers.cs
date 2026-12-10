using System.Net;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Aml.Tests;

/// <summary>A stand-in Ollama server (no network): what a model reader sends and what it is answered.</summary>
internal static class OllamaStandIn
{
    internal sealed class Server(Func<HttpRequestMessage, CancellationToken, HttpResponseMessage> reply) : HttpMessageHandler
    {
        public JsonNode? Body { get; private set; }
        public Uri? Uri { get; private set; }

        protected override HttpResponseMessage Send(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            (Uri, Body) = (request.RequestUri, JsonNode.Parse(request.Content!.ReadAsStream(cancellationToken)));
            return reply(request, cancellationToken);
        }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(Send(request, cancellationToken));
    }

    internal static HttpResponseMessage Reply(string content, HttpStatusCode status = HttpStatusCode.OK) =>
        new(status) { Content = new StringContent(JsonSerializer.Serialize(new { model = "gemma4", message = new { role = "assistant", content }, done = true })) };

    // Never answers: only the call's cancellation ends it, so no reply can come before a late timer. The minute only ends a
    // hang (a limit that never fires) with its own failure.
    internal static HttpResponseMessage Held(CancellationToken ct)
    {
        if (!ct.WaitHandle.WaitOne(TimeSpan.FromMinutes(1))) Assert.Fail("The request was not cancelled within a minute");
        throw new OperationCanceledException(ct);
    }
}

// Cancels the caller on its first call, then waits for the cancellation to reach it.
internal sealed class HeldServer(CancellationTokenSource caller) : HttpMessageHandler
{
    public int Calls { get; private set; }

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        Calls++;
        await caller.CancelAsync();
        await Task.Delay(Timeout.Infinite, cancellationToken);
        throw new InvalidOperationException("not reached");
    }
}

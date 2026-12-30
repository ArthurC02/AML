using System.Net;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Aml.Tests;

internal static class LlmStandIn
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
        new(status) { Content = new StringContent(JsonSerializer.Serialize(new { model = "gemma4", choices = new[] { new { message = new { role = "assistant", content } } }, usage = new { prompt_tokens = 20_000 } })) };

    internal static HttpResponseMessage Held(CancellationToken ct)
    {
        if (!ct.WaitHandle.WaitOne(TimeSpan.FromMinutes(1))) Assert.Fail("The request was not cancelled within a minute");
        throw new OperationCanceledException(ct);
    }
}

internal sealed class HeldServer(CancellationTokenSource caller) : HttpMessageHandler
{
    public int Calls { get; private set; }

    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        Calls++;
        caller.Cancel();
        return HeldAsync(cancellationToken);
    }

    private static async Task<HttpResponseMessage> HeldAsync(CancellationToken cancellationToken)
    {
        await Task.Delay(Timeout.Infinite, cancellationToken);
        throw new InvalidOperationException("not reached");
    }
}

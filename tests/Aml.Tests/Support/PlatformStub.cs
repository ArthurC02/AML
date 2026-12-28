using System.Net;
using System.Text;
using Aml.Core.Cases.Codes;

namespace Aml.Tests;

public sealed class PlatformStub(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> reply) : HttpMessageHandler
{
    public PlatformStub(Func<HttpRequestMessage, HttpResponseMessage> reply) : this((r, _) => Task.FromResult(reply(r))) { }

    public List<(HttpRequestMessage Request, string Body)> Sent { get; } = [];

    public static PlatformStub Replying(HttpStatusCode status, string body = "", string mediaType = "application/json") =>
        new(_ => new HttpResponseMessage(status) { Content = new StringContent(body, Encoding.UTF8, mediaType) });

    public static PlatformStub Document(DocumentId documentId, string document) => new(r => new HttpResponseMessage(HttpStatusCode.OK)
    {
        Content = r.Method == HttpMethod.Get
            ? new StringContent($$"""{"schemaVersion":2,"document":{{document}}}""", Encoding.UTF8, "application/json")
            : new StringContent($$"""{"schemaVersion":2,"documentId":"{{documentId}}","document":{{document}}}""" + "\n" + """{"schemaVersion":2,"end":true,"complete":true,"pending":[]}""" + "\n",
                Encoding.UTF8, GetDocumentsRequest.MediaType),
    });

    public static HttpClient Client(PlatformStub stub) => new(stub) { BaseAddress = new Uri("http://platform.test/") };

    public static bool KnownCode(string code, string kind) => CodeCatalog.All.ContainsKey((kind, code));

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        Sent.Add((request, request.Content is null ? "" : await request.Content.ReadAsStringAsync(cancellationToken)));
        return await reply(request, cancellationToken);
    }
}

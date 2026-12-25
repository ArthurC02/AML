using System.Diagnostics;
using System.Net;
using System.Net.Http.Headers;

namespace Aml.Infra.GoogleCloud;

public sealed class GoogleApi(HttpClient http, IGoogleTokens tokens, TimeProvider clock)
{
    public const string HttpClientName = "aml-google";

    private readonly GoogleRequests requests = new(http, clock);

    public static HttpMessageHandler Handler(bool useProxy) => new SocketsHttpHandler
    {
        UseProxy = useProxy,
        ActivityHeadersPropagator = DistributedContextPropagator.CreateNoOutputPropagator(),
        AllowAutoRedirect = false,
        UseCookies = false,
        PooledConnectionLifetime = TimeSpan.FromMinutes(2),
    };

    public Task<HttpResponseMessage> SendAsync(Func<HttpRequestMessage> request, CancellationToken ct, params HttpStatusCode[] expects) =>
        requests.SendAsync(() => AuthorizedAsync(request, ct), expects, ct);

    private async Task<HttpRequestMessage> AuthorizedAsync(Func<HttpRequestMessage> request, CancellationToken ct)
    {
        var bearer = new AuthenticationHeaderValue("Bearer", await tokens.AccessAsync(ct).ConfigureAwait(false));
        var message = request();
        message.Headers.Authorization = bearer;
        return message;
    }
}

public sealed class GoogleApiException(HttpStatusCode? status, string message, Exception? inner = null) : Exception(message, inner)
{
    public HttpStatusCode? Status => status;
}

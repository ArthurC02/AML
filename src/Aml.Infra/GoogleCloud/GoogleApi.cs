using System.Diagnostics;
using System.Net;
using System.Net.Http.Headers;

namespace Aml.Infra.GoogleCloud;

/// <summary>One REST call to a Google API as this process's identity. A transport failure, 408, 429 and 5xx are tried again,
/// so a write that did land may be sent twice: every write here must be one whose repeat is harmless or refused.</summary>
public sealed class GoogleApi(HttpClient http, IGoogleTokens tokens, TimeProvider clock)
{
    public const string HttpClientName = "aml-google";

    private readonly GoogleRequests requests = new(http, clock);

    /// <summary>No redirect is followed, which would hand the token on, and no trace context leaves with a request.</summary>
    /// <param name="useProxy">The system's proxy, which a bank's host may need to reach Google; never for the metadata server.</param>
    public static HttpMessageHandler Handler(bool useProxy) => new SocketsHttpHandler
    {
        UseProxy = useProxy,
        ActivityHeadersPropagator = DistributedContextPropagator.CreateNoOutputPropagator(),
        AllowAutoRedirect = false,
        UseCookies = false,
        PooledConnectionLifetime = TimeSpan.FromMinutes(2),
    };

    /// <summary>A success, or a status the caller <paramref name="expects"/> (a 404, a 412), which it reads itself; any other is
    /// <see cref="GoogleApiException"/>. The caller disposes the answer, whose body is not yet read.</summary>
    /// <param name="request">Built anew for each attempt: a sent request cannot be sent again.</param>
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

/// <summary>Never quotes the request or the answer, which can hold a page's text or a name.</summary>
public sealed class GoogleApiException(HttpStatusCode? status, string message, Exception? inner = null) : Exception(message, inner)
{
    /// <summary>Null: no answer came.</summary>
    public HttpStatusCode? Status => status;
}

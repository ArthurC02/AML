using System.Net;

namespace Aml.Infra.PublicTextReading.Web.Fetch;

/// <summary>One request to a site under the generic agent name; the site's delay runs from its reply or its failure.</summary>
internal sealed class SiteRequests : IDisposable
{
    private readonly HttpClient _http;
    private readonly string _agent;
    private readonly Sites _sites;

    public SiteRequests(string agent, HttpMessageHandler handler, Sites sites)
    {
        // The time limit is RequestTimeout per request, body included; HttpClient's own would end at the headers.
        _http = new HttpClient(handler) { Timeout = Timeout.InfiniteTimeSpan };
        (_agent, _sites) = (agent, sites);
    }

    public void Dispose() => _http.Dispose();

    public async Task<HttpResponseMessage> SendAsync(Uri url, Site host, Robots robots, CancellationToken ct)
    {
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, url) { Version = HttpVersion.Version11 };
            request.Headers.UserAgent.ParseAdd(_agent);
            return await _http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
        }
        finally
        {
            _sites.Paced(host, robots);
        }
    }
}

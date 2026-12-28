using System.Net;
using System.Net.Sockets;
using Aml.Core.PublicTextReading.Documents;
using Aml.Infra.Net;

namespace Aml.Infra.PublicTextReading.Web.Fetch;

internal sealed class SiteRobots
{
    private readonly Sites _sites;
    private readonly SiteRequests _requests;
    private readonly Func<string, CancellationToken, Task<IPAddress[]>> _resolve;

    public SiteRobots(Sites sites, SiteRequests requests, Func<string, CancellationToken, Task<IPAddress[]>> resolve) =>
        (_sites, _requests, _resolve) = (sites, requests, resolve);

    public async Task<(Robots? Robots, string? Problem)> RobotsOf(Uri url, CancellationToken ct)
    {
        if (await UrlGuard.RefusalAsync(url, _resolve, ct).ConfigureAwait(false) is { } refused) return (null, refused);
        if (_sites.Known(url.Authority) is { } known) return (known, null);
        using var gate = await _sites.EnterAsync(url.Authority, robotsGate: true, ct).ConfigureAwait(false);
        if (_sites.Known(gate.Site) is { } remembered) return (remembered, null);
        (string? Text, string? Problem) read;
        try
        {
            read = await FetchRobotsAsync(url, ct).ConfigureAwait(false);
        }
        catch (HttpRequestException e) when (e.InnerException is AddressRefusedException)
        {
            return (null, DocumentProblems.UrlNotAllowed);
        }
        catch (Exception e) when (e is HttpRequestException or IOException or SocketException || e is OperationCanceledException && !ct.IsCancellationRequested)
        {
            return (null, DocumentProblems.RobotsUnavailable);
        }
        if (read.Text is null) return (null, read.Problem);
        return (_sites.Remember(gate.Site, Robots.Parse(read.Text, _requests.Agent)), null);
    }

    private async Task<(string? Text, string? Problem)> FetchRobotsAsync(Uri url, CancellationToken ct)
    {
        var at = new Uri(url, "/robots.txt");
        string? text = null, problem = null;
        for (var hop = 0; hop <= Replies.MaxRedirects && text is null && problem is null; hop++)
            (text, problem, at) = await RobotsHopAsync(at, hop, ct).ConfigureAwait(false);
        return problem is not null ? (null, problem) : (text ?? "", null);
    }

    private async Task<(string? Text, string? Problem, Uri Next)> RobotsHopAsync(Uri at, int hop, CancellationToken ct)
    {
        if (await UrlGuard.RefusalAsync(at, _resolve, ct).ConfigureAwait(false) is { } refused) return (null, refused, at);
        using var site = await _sites.EnterAsync(at.Authority, robotsGate: false, ct).ConfigureAwait(false);
        if (!await _sites.WaitTurnAsync(site.Site, robots: null, ct).ConfigureAwait(false)) return (null, DocumentProblems.RobotsUnavailable, at);
        using var limit = _sites.RequestLimit();
        using var request = CancellationTokenSource.CreateLinkedTokenSource(ct, limit.Token);
        using var reply = await _requests.SendAsync(at, site.Site, Robots.AllowAll, request.Token).ConfigureAwait(false);
        var status = (int)reply.StatusCode;
        if (status is >= 300 and < 400 && reply.Headers.Location is { } location && hop < Replies.MaxRedirects) return (null, null, new Uri(at, location));
        if (reply.IsSuccessStatusCode)
        {
            var text = await Replies.ReadAtMost(reply, Robots.MaxBytes, request.Token, truncate: true).ConfigureAwait(false);
            return (System.Text.Encoding.UTF8.GetString(text!), null, at);
        }
        return status is >= 300 and < 500 and not 429 ? ("", null, at) : (null, DocumentProblems.RobotsUnavailable, at);
    }
}

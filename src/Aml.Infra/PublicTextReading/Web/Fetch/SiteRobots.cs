using System.Net;
using System.Net.Sockets;
using Aml.Core.PublicTextReading.Pages;
using Aml.Infra.Net;

namespace Aml.Infra.PublicTextReading.Web.Fetch;

/// <summary>A site's robots.txt (RFC 9309): read through the guard, its redirects followed, remembered in <see cref="Sites"/>.</summary>
internal sealed class SiteRobots
{
    private readonly Sites _sites;
    private readonly SiteRequests _requests;
    private readonly string _agent;
    private readonly Func<string, CancellationToken, Task<IPAddress[]>> _resolve;
    private readonly TimeProvider _clock;

    public SiteRobots(Sites sites, SiteRequests requests, string agent, Func<string, CancellationToken, Task<IPAddress[]>> resolve, TimeProvider clock) =>
        (_sites, _requests, _agent, _resolve, _clock) = (sites, requests, agent, resolve, clock);

    // A robots.txt that cannot be read is not remembered, so the next request asks again. Concurrent first requests to a
    // site wait on its robots gate, so its robots.txt is fetched once.
    public async Task<(Robots? Robots, string? Problem)> RobotsOf(Uri url, CancellationToken ct)
    {
        if (_sites.Known(url.Authority) is { } known) return (known, null);
        using var gate = await _sites.EnterAsync(url.Authority, robotsGate: true, ct).ConfigureAwait(false);
        if (_sites.Known(gate.Site) is { } remembered) return (remembered, null);
        (Robots? Robots, string? Problem) read;
        try
        {
            read = await FetchRobotsAsync(url, ct).ConfigureAwait(false);
        }
        catch (HttpRequestException e) when (e.InnerException is AddressRefusedException)
        {
            return (null, PageProblems.UrlNotAllowed);
        }
        catch (Exception e) when (e is HttpRequestException or IOException or SocketException || e is OperationCanceledException && !ct.IsCancellationRequested)
        {
            return (null, PageProblems.RobotsUnavailable);
        }
        if (read.Robots is { } robots) _sites.Remember(gate.Site, robots);
        return read;
    }

    // RFC 9309 §2.3.1.2: up to five redirects are followed; a redirect left over counts as no robots.txt.
    private async Task<(Robots? Robots, string? Problem)> FetchRobotsAsync(Uri url, CancellationToken ct)
    {
        var at = new Uri(url, "/robots.txt");
        Robots? robots = null;
        string? problem = null;
        for (var hop = 0; hop <= Replies.MaxRedirects && robots is null && problem is null; hop++)
            (robots, problem, at) = await RobotsHopAsync(at, hop, ct).ConfigureAwait(false);
        return problem is not null ? (null, problem) : (robots ?? Robots.AllowAll, null);
    }

    // A robots.txt redirect may lead to another site: that hop waits its turn there.
    private async Task<(Robots? Robots, string? Problem, Uri Next)> RobotsHopAsync(Uri at, int hop, CancellationToken ct)
    {
        if (await UrlGuard.RefusalAsync(at, _resolve, ct).ConfigureAwait(false) is { } refused) return (null, refused, at);
        using var site = await _sites.EnterAsync(at.Authority, robotsGate: false, ct).ConfigureAwait(false);
        if (!await _sites.WaitTurnAsync(site.Site, robots: null, ct).ConfigureAwait(false)) return (null, PageProblems.RobotsUnavailable, at);
        using var limit = new CancellationTokenSource(PoliteFetcher.RequestTimeout, _clock);
        using var request = CancellationTokenSource.CreateLinkedTokenSource(ct, limit.Token);
        using var reply = await _requests.SendAsync(at, site.Site, Robots.AllowAll, request.Token).ConfigureAwait(false);
        var status = (int)reply.StatusCode;
        if (status is >= 300 and < 400 && reply.Headers.Location is { } location && hop < Replies.MaxRedirects) return (null, null, new Uri(at, location));
        if (reply.IsSuccessStatusCode)
        {
            var text = await Replies.ReadAtMost(reply, Robots.MaxBytes, request.Token, truncate: true).ConfigureAwait(false);
            return (Robots.Parse(System.Text.Encoding.UTF8.GetString(text!), _agent), null, at);
        }
        return status is >= 300 and < 500 and not 429 ? (Robots.AllowAll, null, at) : (null, PageProblems.RobotsUnavailable, at);
    }
}

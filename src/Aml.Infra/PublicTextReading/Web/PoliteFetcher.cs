using System.Net;
using System.Net.Sockets;
using Aml.Core.PublicTextReading.Pages;

namespace Aml.Infra.PublicTextReading.Web;

/// <summary>A well-behaved crawler (external-sources.md#fetching). It follows redirects itself so every hop is checked against
/// its own site's robots.txt and delay; every request, robots.txt included, passes the <see cref="UrlGuard"/> first.</summary>
/// <remarks>
/// Gate order: a site's robots gate, then one request gate (that site's or, for a robots.txt redirect, another's); a
/// request gate is held only around one request and its reply, so no fetch ever holds two request gates. The hosts gate
/// is taken last and never waits on another.
/// </remarks>
public sealed class PoliteFetcher : IDisposable
{
    public const int MaxBytes = 10 * 1024 * 1024, MaxRedirects = 5;

    /// <summary>To the end of the body; a site's wait before it not counted.</summary>
    public static readonly TimeSpan RequestTimeout = TimeSpan.FromSeconds(30);

    /// <summary>RFC 9309 §2.4: at most 24 hours.</summary>
    public static readonly TimeSpan RobotsMaxAge = TimeSpan.FromHours(24);

    // ponytail: soft cap on the sites remembered; past it, sites not in use and past their delay are dropped (their
    // robots.txt is fetched again). Raise it, or add an idle time limit, if many more distinct sites are fetched.
    public const int MaxHosts = 1024;

    private readonly Func<string, CancellationToken, Task<IPAddress[]>> _resolve;
    private readonly TimeProvider _clock;
    private readonly Sites _sites;
    private readonly SiteRequests _requests;
    private readonly SiteRobots _robots;

    public PoliteFetcher(string agent, TimeSpan delay, Func<string, CancellationToken, Task<IPAddress[]>> resolve, HttpMessageHandler? handler = null,
        TimeProvider? clock = null)
    {
        (_resolve, _clock) = (resolve, clock ?? TimeProvider.System);
        _sites = new Sites(delay, _clock);
        _requests = new SiteRequests(agent, handler ?? UrlGuard.Handler(resolve), _sites);
        _robots = new SiteRobots(_sites, _requests, agent, resolve, _clock);
    }

    // The hosts gate is not disposed: a fetch still in flight leaves its site through it, and it holds no wait handle.
    public void Dispose() => _requests.Dispose();

    public async Task<FetchResult> GetAsync(Uri url, CancellationToken ct = default)
    {
        try
        {
            return await FollowAsync(url, ct).ConfigureAwait(false);
        }
        catch (HttpRequestException e) when (e.InnerException is AddressRefusedException)
        {
            return Problem(PageProblems.UrlNotAllowed);
        }
        // A cancellation the caller did not ask for is the request's time limit: a connection that timed out.
        catch (Exception e) when (e is HttpRequestException or IOException or SocketException || e is OperationCanceledException && !ct.IsCancellationRequested)
        {
            return Problem(PageProblems.Unreachable);
        }
    }

    private async Task<FetchResult> FollowAsync(Uri url, CancellationToken ct)
    {
        FetchResult? result = null;
        for (var hop = 0; hop <= MaxRedirects && result is null; hop++) (result, url) = await HopAsync(url, ct).ConfigureAwait(false);
        return result ?? Problem(PageProblems.TooManyRedirects);
    }

    private async Task<(FetchResult? Result, Uri Next)> HopAsync(Uri url, CancellationToken ct)
    {
        if (await UrlGuard.RefusalAsync(url, _resolve, ct).ConfigureAwait(false) is { } refused) return (Problem(refused), url);
        var (robots, robotsProblem) = await _robots.RobotsOf(url, ct).ConfigureAwait(false);
        if (robots is null) return (Problem(robotsProblem!), url);
        if (!robots.Allows(url.PathAndQuery)) return (Problem(PageProblems.RobotsDisallowed), url);
        // This hop's own site; released at the end of the hop, before the next hop's site is entered.
        using var site = await _sites.EnterAsync(url.Authority, robotsGate: false, ct).ConfigureAwait(false);
        await _sites.WaitTurnAsync(site.Site, ct).ConfigureAwait(false);
        using var limit = new CancellationTokenSource(RequestTimeout, _clock);
        using var request = CancellationTokenSource.CreateLinkedTokenSource(ct, limit.Token);
        using var reply = await _requests.SendAsync(url, site.Site, robots, request.Token).ConfigureAwait(false);
        var status = (int)reply.StatusCode;
        if (status is >= 300 and < 400 && reply.Headers.Location is { } location) return (null, new Uri(url, location));
        if (!reply.IsSuccessStatusCode) return (new FetchResult(null, PageProblems.HttpStatus(status), status is 408 or 429 or >= 500), url);
        var type = (reply.Content.Headers.ContentType?.MediaType ?? "").ToLowerInvariant();
        if (type == "application/x-pdf") type = "application/pdf";
        if (type is not ("text/html" or "application/xhtml+xml" or "application/pdf")) return (Problem(PageProblems.UnsupportedMediaType), url);
        if (reply.Content.Headers.ContentLength > MaxBytes) return (Problem(PageProblems.TooLarge), url);
        var body = await ReadAtMost(reply, MaxBytes, request.Token).ConfigureAwait(false);
        return (body is null ? Problem(PageProblems.TooLarge) : new FetchResult(new Fetched(url, type, body)), url);
    }

    // ROBOTS_UNAVAILABLE and UNREACHABLE are transient: the fetch job retries them; every other problem refuses the page.
    private static FetchResult Problem(string problem) =>
        new(null, problem, problem is PageProblems.RobotsUnavailable or PageProblems.Unreachable);

    /// <summary>Null past <paramref name="max"/>, or cut at it with <paramref name="truncate"/>.</summary>
    internal static async Task<byte[]?> ReadAtMost(HttpResponseMessage reply, int max, CancellationToken ct, bool truncate = false)
    {
        await using var stream = await reply.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
        using var copy = new MemoryStream();
        var buffer = new byte[81920];
        int read;
        while ((read = await stream.ReadAsync(buffer, ct).ConfigureAwait(false)) > 0 && copy.Length + read <= max) copy.Write(buffer, 0, read);
        if (read == 0) return copy.ToArray();
        if (!truncate) return null;
        copy.Write(buffer, 0, max - (int)copy.Length);
        return copy.ToArray();
    }
}

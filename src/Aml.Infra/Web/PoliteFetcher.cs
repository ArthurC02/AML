using System.Net;
using System.Net.Sockets;
using Aml.Core.Pages;

namespace Aml.Infra.Web;

/// <summary>A fetched page or file, as received.</summary>
public sealed record Fetched(Uri Url, string MediaType, byte[] Body);

/// <summary>The page, or the problem that stopped the fetch (<see cref="PageProblems"/>) and whether asking again later may help.</summary>
public sealed record FetchResult(Fetched? Page, string? Problem = null, bool Transient = false);

/// <summary>
/// Fetches pages the way a well-behaved crawler does (external-sources.md#fetching): it follows each site's robots.txt, waits between
/// requests to one site (the site's Crawl-delay if longer), follows redirects itself so every hop is checked against its
/// own site's robots.txt and delay, takes only HTML and PDF, and stops reading past MaxBytes. Every request, robots.txt
/// and redirect hops included, passes the <see cref="UrlGuard"/> first. One request at a time per site, read to its end
/// before the site's next request starts; different sites do not wait on each other.
/// A robots.txt that fails (5xx, 429, unreachable, timeout) means the site is not crawled now; it is asked again next time.
/// </summary>
/// <remarks>
/// Lock order: a site's robots gate, then one request gate (that site's or, for a robots.txt redirect, another's); a
/// request gate is held only around one request and its reply, so no fetch ever holds two request gates.
/// </remarks>
public sealed class PoliteFetcher : IDisposable
{
    public const int MaxBytes = 10 * 1024 * 1024, MaxRedirects = 5;

    /// <summary>One request from sending it to the end of its body (a site's wait before it not counted), on the injected clock.</summary>
    public static readonly TimeSpan RequestTimeout = TimeSpan.FromSeconds(30);

    /// <summary>How long a site's robots.txt is used before it is read again (RFC 9309 §2.4: at most 24 hours).</summary>
    public static readonly TimeSpan RobotsMaxAge = TimeSpan.FromHours(24);

    // ponytail: soft cap on the sites remembered; past it, sites not in use and past their delay are dropped (their
    // robots.txt is fetched again). Raise it, or add an idle time limit, if many more distinct sites are fetched.
    public const int MaxHosts = 1024;

    private readonly HttpClient _http;
    private readonly string _agent;
    private readonly TimeSpan _delay;
    private readonly Func<string, CancellationToken, Task<IPAddress[]>> _resolve;
    private readonly TimeProvider _clock;
    // Every Host field is read and written under this lock, never held across an await.
    private readonly Dictionary<string, Host> _hosts = new(StringComparer.OrdinalIgnoreCase);

    /// <param name="resolve">Host name to addresses: the DNS for the guard (Dns.GetHostAddressesAsync), a table in tests.</param>
    /// <param name="handler">For tests; by default the guard's own handler (<see cref="UrlGuard.Handler"/>).</param>
    public PoliteFetcher(string agent, TimeSpan delay, Func<string, CancellationToken, Task<IPAddress[]>> resolve, HttpMessageHandler? handler = null,
        TimeProvider? clock = null)
    {
        // The time limit is RequestTimeout per request, body included; HttpClient's own would end at the headers.
        _http = new HttpClient(handler ?? UrlGuard.Handler(resolve)) { Timeout = Timeout.InfiniteTimeSpan };
        (_agent, _delay, _resolve, _clock) = (agent, delay, resolve, clock ?? TimeProvider.System);
    }

    public void Dispose() => _http.Dispose();

    /// <summary>The sites currently remembered (robots.txt, next request time), for tests of the cap.</summary>
    internal int HostCount { get { lock (_hosts) return _hosts.Count; } }

    /// <summary>The page, or why not: the guard, robots.txt, the reply's status, media type or size, or the redirect limit.</summary>
    public async Task<FetchResult> GetAsync(Uri url, CancellationToken ct = default)
    {
        try
        {
            FetchResult? result = null;
            for (var hop = 0; hop <= MaxRedirects && result is null; hop++) (result, url) = await HopAsync(url, ct).ConfigureAwait(false);
            return result ?? Problem(PageProblems.TooManyRedirects);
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

    // One hop of a fetch: the URL guarded, its own site's robots.txt and turn, its request; the page or the problem that ends
    // the fetch, or none and the URL its redirect names.
    private async Task<(FetchResult? Result, Uri Next)> HopAsync(Uri url, CancellationToken ct)
    {
        if (await UrlGuard.RefusalAsync(url, _resolve, ct).ConfigureAwait(false) is { } refused) return (Problem(refused), url);
        var (robots, robotsProblem) = await RobotsOf(url, ct).ConfigureAwait(false);
        if (robots is null) return (Problem(robotsProblem!), url);
        if (!robots.Allows(url.PathAndQuery)) return (Problem(PageProblems.RobotsDisallowed), url);
        // This hop's own site; released at the end of the hop, before the next hop's site is entered.
        using var site = await EnterAsync(url.Authority, robotsGate: false, ct).ConfigureAwait(false);
        await WaitTurnAsync(site.Host, ct).ConfigureAwait(false);
        using var limit = new CancellationTokenSource(RequestTimeout, _clock);
        using var request = CancellationTokenSource.CreateLinkedTokenSource(ct, limit.Token);
        using var reply = await SendAsync(url, site.Host, robots, request.Token).ConfigureAwait(false);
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

    // ROBOTS_UNAVAILABLE and UNREACHABLE may pass; the rest stand.
    private static FetchResult Problem(string problem) =>
        new(null, problem, problem is PageProblems.RobotsUnavailable or PageProblems.Unreachable);

    // No robots while the site's robots.txt cannot be read; that is not remembered, so the next request asks again.
    // Concurrent first requests to a site wait on its robots gate, so its robots.txt is fetched once; it is used for
    // RobotsMaxAge, then read again.
    private async Task<(Robots? Robots, string? Problem)> RobotsOf(Uri url, CancellationToken ct)
    {
        lock (_hosts)
            if (Fresh(_hosts.GetValueOrDefault(url.Authority)) is { } known) return (known, null);
        using var gate = await EnterAsync(url.Authority, robotsGate: true, ct).ConfigureAwait(false);
        lock (_hosts)
            if (Fresh(gate.Host) is { } known) return (known, null);
        Robots? robots = null;
        try
        {
            // RFC 9309 §2.3.1.2: up to five redirects are followed; a redirect left over counts as no robots.txt.
            var at = new Uri(url, "/robots.txt");
            string? problem = null;
            for (var hop = 0; hop <= MaxRedirects && robots is null && problem is null; hop++)
                (robots, problem, at) = await RobotsHopAsync(at, hop, ct).ConfigureAwait(false);
            if (problem is not null) return (null, problem);
            robots ??= Robots.AllowAll;
        }
        catch (HttpRequestException e) when (e.InnerException is AddressRefusedException)
        {
            return (null, PageProblems.UrlNotAllowed);
        }
        catch (Exception e) when (e is HttpRequestException or IOException or SocketException || e is OperationCanceledException && !ct.IsCancellationRequested)
        {
            return (null, PageProblems.RobotsUnavailable);
        }
        lock (_hosts)
        {
            // The site's Crawl-delay holds from the robots.txt request on.
            if (robots.CrawlDelay is { } d && d > _delay) Later(gate.Host, _clock.GetUtcNow() + d);
            (gate.Host.Robots, gate.Host.RobotsUntil) = (robots, _clock.GetUtcNow() + RobotsMaxAge);
        }
        return (robots, null);
    }

    // One hop of a robots.txt request: the URL guarded, the hop's own site (a robots.txt redirect may lead to another) entered
    // for its turn and released before the next hop; the rules read, all allowed (a 3xx left over or a 4xx but 429), or the
    // problem that stops the fetch; else none and the URL its redirect names (the last hop's redirect is not followed).
    private async Task<(Robots? Robots, string? Problem, Uri Next)> RobotsHopAsync(Uri at, int hop, CancellationToken ct)
    {
        if (await UrlGuard.RefusalAsync(at, _resolve, ct).ConfigureAwait(false) is { } refused) return (null, refused, at);
        using var site = await EnterAsync(at.Authority, robotsGate: false, ct).ConfigureAwait(false);
        await WaitTurnAsync(site.Host, ct).ConfigureAwait(false);
        using var limit = new CancellationTokenSource(RequestTimeout, _clock);
        using var request = CancellationTokenSource.CreateLinkedTokenSource(ct, limit.Token);
        using var reply = await SendAsync(at, site.Host, Robots.AllowAll, request.Token).ConfigureAwait(false);
        var status = (int)reply.StatusCode;
        if (status is >= 300 and < 400 && reply.Headers.Location is { } location && hop < MaxRedirects) return (null, null, new Uri(at, location));
        if (reply.IsSuccessStatusCode)
        {
            var text = await ReadAtMost(reply, Robots.MaxBytes, request.Token, truncate: true).ConfigureAwait(false);
            return (Robots.Parse(System.Text.Encoding.UTF8.GetString(text!), _agent), null, at);
        }
        return status is >= 300 and < 500 and not 429 ? (Robots.AllowAll, null, at) : (null, PageProblems.RobotsUnavailable, at);
    }

    // Under the lock: the site's robots.txt rules while they are younger than RobotsMaxAge.
    private Robots? Fresh(Host? host) => host?.Robots is { } robots && _clock.GetUtcNow() < host.RobotsUntil ? robots : null;

    // Both called with the request gate of the url's site held: the wait and the request are that site's only one.
    private async Task WaitTurnAsync(Host host, CancellationToken ct)
    {
        TimeSpan wait;
        lock (_hosts) wait = host.Next - _clock.GetUtcNow();
        if (wait > TimeSpan.Zero) await Task.Delay(wait, _clock, ct).ConfigureAwait(false);
    }

    private async Task<HttpResponseMessage> SendAsync(Uri url, Host host, Robots robots, CancellationToken ct)
    {
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, url) { Version = HttpVersion.Version11 };
            request.Headers.UserAgent.ParseAdd(_agent);
            return await _http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
        }
        finally
        {
            var gap = robots.CrawlDelay is { } d && d > _delay ? d : _delay;
            lock (_hosts) Later(host, _clock.GetUtcNow() + gap);
        }
    }

    // A site's next request time only moves later (a robots.txt Crawl-delay and a request may set it in either order).
    private static void Later(Host host, DateTimeOffset next)
    {
        if (next > host.Next) host.Next = next;
    }

    // The site's entry, kept while in use, and one of its two gates entered (WaitAsync observes ct).
    private async Task<Site> EnterAsync(string authority, bool robotsGate, CancellationToken ct)
    {
        Host host;
        lock (_hosts)
        {
            host = HostOf(authority);
            host.Users++;
        }
        var gate = robotsGate ? host.RobotsGate : host.Gate;
        try
        {
            await gate.WaitAsync(ct).ConfigureAwait(false);
        }
        catch
        {
            lock (_hosts) host.Users--;
            throw;
        }
        return new Site(this, host, gate);
    }

    // Under the lock: the site's entry, made on its first use; at the cap, the sites not in use are dropped first.
    private Host HostOf(string authority)
    {
        if (_hosts.TryGetValue(authority, out var host)) return host;
        if (_hosts.Count >= MaxHosts) Evict();
        return _hosts[authority] = new Host();
    }

    // Under the lock: drops the sites no fetch is using or waiting for and whose next request time has passed, so a
    // dropped site's next request is never closer to its last than the delay.
    private void Evict()
    {
        var now = _clock.GetUtcNow();
        foreach (var (key, host) in _hosts.ToArray())
            if (host.Users == 0 && host.Next <= now) _hosts.Remove(key);
    }

    [System.Diagnostics.CodeAnalysis.SuppressMessage("Design", "CA1001", Justification = "The gates never create a wait handle; a dropped site's gates are left to the collector.")]
    private sealed class Host
    {
        public readonly SemaphoreSlim Gate = new(1, 1), RobotsGate = new(1, 1);
        public Robots? Robots;
        public DateTimeOffset RobotsUntil, Next;
        public int Users;
    }

    private sealed class Site(PoliteFetcher owner, Host host, SemaphoreSlim gate) : IDisposable
    {
        public Host Host => host;

        public void Dispose()
        {
            gate.Release();
            lock (owner._hosts) host.Users--;
        }
    }

    /// <summary>The body, at most <paramref name="max"/> bytes: null past it, or cut at it with <paramref name="truncate"/>.</summary>
    internal static async Task<byte[]?> ReadAtMost(HttpResponseMessage reply, int max, CancellationToken ct, bool truncate = false)
    {
        await using var stream = await reply.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
        using var copy = new MemoryStream();
        var buffer = new byte[81920];
        int read;
        while ((read = await stream.ReadAsync(buffer, ct).ConfigureAwait(false)) > 0)
        {
            if (copy.Length + read <= max)
            {
                copy.Write(buffer, 0, read);
                continue;
            }
            if (!truncate) return null;
            copy.Write(buffer, 0, max - (int)copy.Length);
            break;
        }
        return copy.ToArray();
    }
}

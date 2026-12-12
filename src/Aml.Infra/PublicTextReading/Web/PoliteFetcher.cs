using System.Net;
using System.Net.Sockets;
using Aml.Core.PublicTextReading.Pages;

namespace Aml.Infra.PublicTextReading.Web;

public sealed record Fetched(Uri Url, string MediaType, byte[] Body);

public sealed record FetchResult(Fetched? Page, string? Problem = null, bool Transient = false);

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

    private readonly HttpClient _http;
    private readonly string _agent;
    private readonly TimeSpan _delay;
    private readonly Func<string, CancellationToken, Task<IPAddress[]>> _resolve;
    private readonly TimeProvider _clock;
    // _hosts and every Host field are read and written holding this gate, never across an await; it is not re-entrant, so
    // nothing called while holding it takes it again.
    private readonly SemaphoreSlim _hostsGate = new(1, 1);
    private readonly Dictionary<string, Host> _hosts = new(StringComparer.OrdinalIgnoreCase);

    public PoliteFetcher(string agent, TimeSpan delay, Func<string, CancellationToken, Task<IPAddress[]>> resolve, HttpMessageHandler? handler = null,
        TimeProvider? clock = null)
    {
        // The time limit is RequestTimeout per request, body included; HttpClient's own would end at the headers.
        _http = new HttpClient(handler ?? UrlGuard.Handler(resolve)) { Timeout = Timeout.InfiniteTimeSpan };
        (_agent, _delay, _resolve, _clock) = (agent, delay, resolve, clock ?? TimeProvider.System);
    }

    // The hosts gate is not disposed: a fetch still in flight leaves its site through it, and it holds no wait handle.
    public void Dispose() => _http.Dispose();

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

    // ROBOTS_UNAVAILABLE and UNREACHABLE are transient: the fetch job retries them; every other problem refuses the page.
    private static FetchResult Problem(string problem) =>
        new(null, problem, problem is PageProblems.RobotsUnavailable or PageProblems.Unreachable);

    // A robots.txt that cannot be read is not remembered, so the next request asks again. Concurrent first requests to a
    // site wait on its robots gate, so its robots.txt is fetched once.
    private async Task<(Robots? Robots, string? Problem)> RobotsOf(Uri url, CancellationToken ct)
    {
        if (Known(url.Authority) is { } known) return (known, null);
        using var gate = await EnterAsync(url.Authority, robotsGate: true, ct).ConfigureAwait(false);
        if (Known(gate.Host) is { } remembered) return (remembered, null);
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
        if (read.Robots is { } robots) Remember(gate.Host, robots);
        return read;
    }

    // RFC 9309 §2.3.1.2: up to five redirects are followed; a redirect left over counts as no robots.txt.
    private async Task<(Robots? Robots, string? Problem)> FetchRobotsAsync(Uri url, CancellationToken ct)
    {
        var at = new Uri(url, "/robots.txt");
        Robots? robots = null;
        string? problem = null;
        for (var hop = 0; hop <= MaxRedirects && robots is null && problem is null; hop++)
            (robots, problem, at) = await RobotsHopAsync(at, hop, ct).ConfigureAwait(false);
        return problem is not null ? (null, problem) : (robots ?? Robots.AllowAll, null);
    }

    private void Remember(Host host, Robots robots)
    {
        using var held = HoldHosts();
        // The site's Crawl-delay holds from the robots.txt request on.
        if (robots.CrawlDelay is { } d && d > _delay) Later(host, _clock.GetUtcNow() + d);
        (host.Robots, host.RobotsUntil) = (robots, _clock.GetUtcNow() + RobotsMaxAge);
    }

    // A robots.txt redirect may lead to another site: that hop waits its turn there.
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

    private Robots? Known(string authority)
    {
        using var held = HoldHosts();
        return Fresh(_hosts.GetValueOrDefault(authority));
    }

    private Robots? Known(Host host)
    {
        using var held = HoldHosts();
        return Fresh(host);
    }

    // Holding the hosts gate.
    private Robots? Fresh(Host? host) => host?.Robots is { } robots && _clock.GetUtcNow() < host.RobotsUntil ? robots : null;

    // Both called with the request gate of the url's site held: the wait and the request are that site's only one.
    private async Task WaitTurnAsync(Host host, CancellationToken ct)
    {
        var wait = Until(host);
        if (wait > TimeSpan.Zero) await Task.Delay(wait, _clock, ct).ConfigureAwait(false);
    }

    private TimeSpan Until(Host host)
    {
        using var held = HoldHosts();
        return host.Next - _clock.GetUtcNow();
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
            using var held = HoldHosts();
            Later(host, _clock.GetUtcNow() + gap);
        }
    }

    // A site's next request time only moves later (a robots.txt Crawl-delay and a request may set it in either order).
    private static void Later(Host host, DateTimeOffset next)
    {
        if (next > host.Next) host.Next = next;
    }

    private async Task<Site> EnterAsync(string authority, bool robotsGate, CancellationToken ct)
    {
        var host = Use(authority);
        var gate = robotsGate ? host.RobotsGate : host.Gate;
        try
        {
            await gate.WaitAsync(ct).ConfigureAwait(false);
        }
        catch
        {
            Leave(host);
            throw;
        }
        return new Site(this, host, gate);
    }

    private Host Use(string authority)
    {
        using var held = HoldHosts();
        var host = HostOf(authority);
        host.Users++;
        return host;
    }

    private void Leave(Host host)
    {
        using var held = HoldHosts();
        host.Users--;
    }

    private Held HoldHosts()
    {
        _hostsGate.Wait();
        return new Held(_hostsGate);
    }

    // Holding the hosts gate.
    private Host HostOf(string authority)
    {
        if (_hosts.TryGetValue(authority, out var host)) return host;
        if (_hosts.Count >= MaxHosts) Evict();
        return _hosts[authority] = new Host();
    }

    // Holding the hosts gate. Only sites past their next request time, so a dropped site's next request still keeps the delay.
    private void Evict()
    {
        var now = _clock.GetUtcNow();
        foreach (var key in _hosts.Where(h => h.Value.Users == 0 && h.Value.Next <= now).Select(h => h.Key).ToArray()) _hosts.Remove(key);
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
            owner.Leave(host);
        }
    }

    private readonly struct Held(SemaphoreSlim gate) : IDisposable
    {
        public void Dispose() => gate.Release();
    }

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

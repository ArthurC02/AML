namespace Aml.Infra.PublicTextReading.Web.Fetch;

/// <summary>Each site's robots.txt rules and next request time, kept in memory (external-sources.md#fetching).</summary>
[System.Diagnostics.CodeAnalysis.SuppressMessage("Design", "CA1001", Justification = "The gates never create a wait handle; a fetch still in flight leaves its site through the hosts gate.")]
internal sealed class Sites
{
    private readonly TimeSpan _delay;
    private readonly TimeProvider _clock;
    // _hosts and every Site field are read and written holding this gate, never across an await; it is not re-entrant, so
    // nothing called while holding it takes it again.
    private readonly SemaphoreSlim _hostsGate = new(1, 1);
    private readonly Dictionary<string, Site> _hosts = new(StringComparer.OrdinalIgnoreCase);

    private readonly ISiteTurns? _turns;

    public Sites(TimeSpan delay, TimeProvider clock, ISiteTurns? turns) => (_delay, _clock, _turns) = (delay, clock, turns);

    private TimeSpan Gap(Robots? robots) => robots?.CrawlDelay is { } d && d > _delay ? d : _delay;

    public void Remember(Site host, Robots robots)
    {
        using var held = HoldHosts();
        // The site's Crawl-delay holds from the robots.txt request on.
        if (robots.CrawlDelay is { } d && d > _delay) Later(host, _clock.GetUtcNow() + d);
        (host.Robots, host.RobotsUntil) = (robots, _clock.GetUtcNow() + PoliteFetcher.RobotsMaxAge);
    }

    public Robots? Known(string authority)
    {
        using var held = HoldHosts();
        return Fresh(_hosts.GetValueOrDefault(authority));
    }

    public Robots? Known(Site host)
    {
        using var held = HoldHosts();
        return Fresh(host);
    }

    // Holding the hosts gate.
    private Robots? Fresh(Site? host) => host?.Robots is { } robots && _clock.GetUtcNow() < host.RobotsUntil ? robots : null;

    // Called, as SiteRequests.SendAsync is, with the request gate of the url's site held: the wait and the request are that
    // site's only one, and a process waits for one turn of a site at a time among the others. False: nothing may be sent.
    // `robots` is null for the request that reads them.
    public async Task<bool> WaitTurnAsync(Site host, Robots? robots, CancellationToken ct)
    {
        var wait = Until(host);
        if (wait > TimeSpan.Zero) await Task.Delay(wait, _clock, ct).ConfigureAwait(false);
        return _turns is null || await _turns.TakeAsync(host.Authority, Gap(robots), robots is not null, ct).ConfigureAwait(false);
    }

    private TimeSpan Until(Site host)
    {
        using var held = HoldHosts();
        return host.Next - _clock.GetUtcNow();
    }

    public void Paced(Site host, Robots robots)
    {
        using var held = HoldHosts();
        Later(host, _clock.GetUtcNow() + Gap(robots));
    }

    // A site's next request time only moves later (a robots.txt Crawl-delay and a request may set it in either order).
    private static void Later(Site host, DateTimeOffset next)
    {
        if (next > host.Next) host.Next = next;
    }

    public async Task<SiteHold> EnterAsync(string authority, bool robotsGate, CancellationToken ct)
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
        return new SiteHold(this, host, gate);
    }

    private Site Use(string authority)
    {
        using var held = HoldHosts();
        var host = HostOf(authority);
        host.Users++;
        return host;
    }

    public void Leave(Site host)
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
    private Site HostOf(string authority)
    {
        if (_hosts.TryGetValue(authority, out var host)) return host;
        if (_hosts.Count >= PoliteFetcher.MaxHosts) Evict();
        return _hosts[authority] = new Site(authority);
    }

    // Holding the hosts gate. Only sites past their next request time, so a dropped site's next request still keeps the delay.
    private void Evict()
    {
        var now = _clock.GetUtcNow();
        foreach (var key in _hosts.Where(h => h.Value.Users == 0 && h.Value.Next <= now).Select(h => h.Key).ToArray()) _hosts.Remove(key);
    }

    private readonly struct Held(SemaphoreSlim gate) : IDisposable
    {
        public void Dispose() => gate.Release();
    }
}

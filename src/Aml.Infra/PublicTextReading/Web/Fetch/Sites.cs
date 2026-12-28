namespace Aml.Infra.PublicTextReading.Web.Fetch;

[System.Diagnostics.CodeAnalysis.SuppressMessage("Design", "CA1001", Justification = "The gates never create a wait handle; a fetch still in flight leaves its site through the hosts gate.")]
internal sealed class Sites
{
    private readonly TimeSpan _delay;
    private readonly TimeProvider _clock;
    private readonly SemaphoreSlim _hostsGate = new(1, 1);
    private readonly Dictionary<string, Site> _hosts = new(StringComparer.OrdinalIgnoreCase);

    private readonly ISiteTurns? _turns;

    public Sites(TimeSpan delay, TimeProvider clock, ISiteTurns? turns) => (_delay, _clock, _turns) = (delay, clock, turns);

    public CancellationTokenSource RequestLimit() => new(PoliteFetcher.RequestTimeout, _clock);

    private TimeSpan Gap(Robots? robots) => robots?.CrawlDelay is { } d && d > _delay ? d : _delay;

    public Robots Remember(Site host, Robots robots)
    {
        using var held = HoldHosts();
        if (robots.CrawlDelay is { } d && d > _delay) Later(host, _clock.GetUtcNow() + d);
        (host.Robots, host.RobotsUntil) = (robots, _clock.GetUtcNow() + PoliteFetcher.RobotsMaxAge);
        return robots;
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

    private Robots? Fresh(Site? host) => host?.Robots is { } robots && _clock.GetUtcNow() < host.RobotsUntil ? robots : null;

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

    private Site HostOf(string authority)
    {
        if (_hosts.TryGetValue(authority, out var host)) return host;
        if (_hosts.Count >= PoliteFetcher.MaxHosts) Evict();
        return _hosts[authority] = new Site(authority);
    }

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

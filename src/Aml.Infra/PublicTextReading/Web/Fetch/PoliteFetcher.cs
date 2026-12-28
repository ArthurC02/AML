using System.Net;
using System.Net.Sockets;
using Aml.Core.PublicTextReading.Documents;
using Aml.Infra.Net;

namespace Aml.Infra.PublicTextReading.Web.Fetch;

public sealed class PoliteFetcher : IDisposable
{
    public const int MaxBytes = 10 * 1024 * 1024;

    public static readonly TimeSpan RequestTimeout = TimeSpan.FromSeconds(30);

    public static readonly TimeSpan RobotsMaxAge = TimeSpan.FromHours(24);

    public const int MaxHosts = 1024;

    private readonly Func<string, CancellationToken, Task<IPAddress[]>> _resolve;
    private readonly Sites _sites;
    private readonly SiteRequests _requests;
    private readonly SiteRobots _robots;

    [System.Diagnostics.CodeAnalysis.SuppressMessage("Design", "AML0023", Justification = "Its manners, and the network, clock and turns it uses")]
    public PoliteFetcher(string agent, TimeSpan delay, Func<string, CancellationToken, Task<IPAddress[]>> resolve, HttpMessageHandler? handler = null,
        TimeProvider? clock = null, ISiteTurns? turns = null)
    {
        _resolve = resolve;
        _sites = new Sites(delay, clock ?? TimeProvider.System, turns);
        _requests = new SiteRequests(agent, handler ?? UrlGuard.Handler(resolve), _sites);
        _robots = new SiteRobots(_sites, _requests, resolve);
    }

    public void Dispose() => _requests.Dispose();

    private static readonly string[] PageTypes = ["text/html", "application/xhtml+xml", "application/pdf"];

    public async Task<FetchResult> GetAsync(Uri url, CancellationToken ct = default)
    {
        try
        {
            return await FollowAsync(url, ct).ConfigureAwait(false);
        }
        catch (HttpRequestException e) when (e.InnerException is AddressRefusedException)
        {
            return Problem(DocumentProblems.UrlNotAllowed);
        }
        catch (Exception e) when (e is HttpRequestException or IOException or SocketException || e is OperationCanceledException && !ct.IsCancellationRequested)
        {
            return Problem(DocumentProblems.Unreachable);
        }
    }

    private async Task<FetchResult> FollowAsync(Uri url, CancellationToken ct)
    {
        FetchResult? result = null;
        for (var hop = 0; hop <= Replies.MaxRedirects && result is null; hop++) (result, url) = await HopAsync(url, ct).ConfigureAwait(false);
        return result ?? Problem(DocumentProblems.TooManyRedirects);
    }

    private async Task<(FetchResult? Result, Uri Next)> HopAsync(Uri url, CancellationToken ct)
    {
        if (await UrlGuard.RefusalAsync(url, _resolve, ct).ConfigureAwait(false) is { } refused) return (Problem(refused), url);
        var (robots, robotsProblem) = await _robots.RobotsOf(url, ct).ConfigureAwait(false);
        if (robots is null) return (Problem(robotsProblem!), url);
        if (!robots.Allows(url.PathAndQuery)) return (Problem(DocumentProblems.RobotsDisallowed), url);
        using var site = await _sites.EnterAsync(url.Authority, robotsGate: false, ct).ConfigureAwait(false);
        if (!await _sites.WaitTurnAsync(site.Site, robots, ct).ConfigureAwait(false)) return (Problem(DocumentProblems.Unreachable), url);
        using var limit = _sites.RequestLimit();
        using var request = CancellationTokenSource.CreateLinkedTokenSource(ct, limit.Token);
        using var reply = await _requests.SendAsync(url, site.Site, robots, request.Token).ConfigureAwait(false);
        var status = (int)reply.StatusCode;
        if (status is >= 300 and < 400 && reply.Headers.Location is { } location) return (null, new Uri(url, location));
        if (!reply.IsSuccessStatusCode) return (new FetchResult(null, DocumentProblems.HttpStatus(status), status is 408 or 429 or >= 500), url);
        var type = (reply.Content.Headers.ContentType?.MediaType ?? "").ToLowerInvariant();
        if (type == "application/x-pdf") type = "application/pdf";
        if (!PageTypes.Contains(type)) return (Problem(DocumentProblems.UnsupportedMediaType), url);
        if (reply.Content.Headers.ContentLength > MaxBytes) return (Problem(DocumentProblems.TooLarge), url);
        var body = await Replies.ReadAtMost(reply, MaxBytes, request.Token).ConfigureAwait(false);
        return (body is null ? Problem(DocumentProblems.TooLarge) : new FetchResult(new Fetched(url, type, body, reply.Content.Headers.ContentType?.CharSet?.Trim('"', ' '))), url);
    }

    private static FetchResult Problem(string problem) =>
        new(null, problem, problem is DocumentProblems.RobotsUnavailable or DocumentProblems.Unreachable);
}

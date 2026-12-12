using System.Net;
using Aml.Core.PublicTextReading.Pages;
using Aml.Core.Search;
using Aml.Infra.PublicTextReading.Web;

namespace Aml.Infra.Search;

/// <summary>Each redirect link is resolved here, every hop through the <see cref="UrlGuard"/>, so everything after the provider
/// sees real URLs only (external-sources.md#the-gemini-provider).</summary>
internal sealed class RedirectLinks(HttpClient http, Func<string, CancellationToken, Task<IPAddress[]>> resolve)
{
    public const string RedirectHost = "vertexaisearch.cloud.google.com";

    // Each link resolved once, however many sources carry it.
    public async Task<List<WebSearchResult>> ResultsAsync(List<(string? Link, string? Title, string? Snippet)> sources, CancellationToken ct)
    {
        var resolved = new Dictionary<string, (string? Url, string? Unresolved)>(StringComparer.Ordinal);
        foreach (var link in sources.Select(s => s.Link).OfType<string>().Distinct(StringComparer.Ordinal))
            resolved[link] = await ResolveAsync(link, ct).ConfigureAwait(false);
        return [.. sources.Select((s, i) => s.Link is { } link
            ? new WebSearchResult(i + 1, resolved[link].Url, s.Title, s.Snippet, resolved[link].Unresolved)
            : new WebSearchResult(i + 1, null, s.Title, s.Snippet, null))];
    }

    // Hop by hop, each through the guard, and the URL reached is guarded too.
    private async Task<(string? Url, string? Unresolved)> ResolveAsync(string link, CancellationToken ct)
    {
        if (!Uri.TryCreate(link, UriKind.Absolute, out var url)) return (null, PageProblems.UrlNotAllowed);
        (Uri? Next, string? Url, string? Unresolved) hop = (url, null, null);
        for (var n = 0; hop.Next is { } next; n++) hop = await HopAsync(next, n, ct).ConfigureAwait(false);
        return (hop.Url, hop.Unresolved);
    }

    // The next URL to follow, or none and where the link ended.
    private async Task<(Uri? Next, string? Url, string? Unresolved)> HopAsync(Uri url, int hop, CancellationToken ct)
    {
        if (await UrlGuard.RefusalAsync(url, resolve, ct).ConfigureAwait(false) is { } refused) return (null, null, refused);
        if (!url.Host.Equals(RedirectHost, StringComparison.OrdinalIgnoreCase)) return (null, url.AbsoluteUri, null);
        if (hop == PoliteFetcher.MaxRedirects) return (null, null, PageProblems.TooManyRedirects);
        var (next, problem) = await RedirectAsync(url, ct).ConfigureAwait(false);
        return (next, null, next is null ? problem : null);
    }

    private async Task<(Uri? Next, string? Problem)> RedirectAsync(Uri url, CancellationToken ct)
    {
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, url) { Version = HttpVersion.Version11 };
            using var reply = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
            var status = (int)reply.StatusCode;
            return status is not (>= 300 and < 400) || reply.Headers.Location is not { } location ? (null, PageProblems.HttpStatus(status)) : (new Uri(url, location), null);
        }
        catch (HttpRequestException e) when (e.InnerException is AddressRefusedException)
        {
            return (null, PageProblems.UrlNotAllowed);
        }
        catch (Exception e) when (e is HttpRequestException or IOException && !ct.IsCancellationRequested)
        {
            return (null, PageProblems.Unreachable);
        }
    }
}

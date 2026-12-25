using System.Net;
using Aml.Core.PublicTextReading.Documents;
using Aml.Core.Search;
using Aml.Infra.Net;

namespace Aml.Infra.Search.Gemini;

internal sealed class RedirectLinks(HttpClient http, Func<string, CancellationToken, Task<IPAddress[]>> resolve)
{
    public const string RedirectHost = "vertexaisearch.cloud.google.com";

    public async Task<List<WebSearchResult>> ResultsAsync(List<(string? Link, string? Title, string? Snippet)> sources, CancellationToken ct)
    {
        var resolved = new Dictionary<string, (string? Url, string? Unresolved)>(StringComparer.Ordinal);
        foreach (var link in sources.Select(s => s.Link).OfType<string>().Distinct(StringComparer.Ordinal))
            resolved[link] = await ResolveAsync(link, ct).ConfigureAwait(false);
        return [.. sources.Select((s, i) => s.Link is { } link
            ? new WebSearchResult(i + 1, resolved[link].Url, s.Title, s.Snippet, resolved[link].Unresolved)
            : new WebSearchResult(i + 1, null, s.Title, s.Snippet, null))];
    }

    private async Task<(string? Url, string? Unresolved)> ResolveAsync(string link, CancellationToken ct)
    {
        if (!Uri.TryCreate(link, UriKind.Absolute, out var url)) return (null, DocumentProblems.UrlNotAllowed);
        (Uri? Next, string? Url, string? Unresolved) hop = (url, null, null);
        for (var n = 0; hop.Next is { } next; n++) hop = await HopAsync(next, n, ct).ConfigureAwait(false);
        return (hop.Url, hop.Unresolved);
    }

    private async Task<(Uri? Next, string? Url, string? Unresolved)> HopAsync(Uri url, int hop, CancellationToken ct)
    {
        if (await UrlGuard.RefusalAsync(url, resolve, ct).ConfigureAwait(false) is { } refused) return (null, null, refused);
        if (!url.Host.Equals(RedirectHost, StringComparison.OrdinalIgnoreCase)) return (null, url.AbsoluteUri, null);
        if (hop == Replies.MaxRedirects) return (null, null, DocumentProblems.TooManyRedirects);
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
            return status is not (>= 300 and < 400) || reply.Headers.Location is not { } location ? (null, DocumentProblems.HttpStatus(status)) : (new Uri(url, location), null);
        }
        catch (HttpRequestException e) when (e.InnerException is AddressRefusedException)
        {
            return (null, DocumentProblems.UrlNotAllowed);
        }
        catch (Exception e) when (e is HttpRequestException or IOException && !ct.IsCancellationRequested)
        {
            return (null, DocumentProblems.Unreachable);
        }
    }
}

using System.Security.Cryptography;
using System.Text;

namespace Aml.Core.Pages;

/// <summary>
/// A received URL as a page key (external-sources.md#received-url-source-2): the rules a URL must meet before anything is
/// fetched, and its canonical form, whose hash is the page id. Whether the host may be reached (the address it resolves
/// to) is the fetcher's URL guard, checked before every request and redirect hop.
/// </summary>
public static class PageUrl
{
    public const int MaxLength = 2048;

    /// <summary>The canonical URL, or the rule the text breaks.</summary>
    public static (string? Canonical, string? Broken) Read(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return (null, "no URL");
        if (text.Length > MaxLength) return (null, $"over {MaxLength} characters");
        // On Unix a path such as "/a/b" parses as an absolute file URI; it is a path, on every platform.
        if (text.StartsWith('/') || !Uri.TryCreate(text, UriKind.Absolute, out var url)) return (null, "not an absolute URL");
        return Broken(url) is { } broken ? (null, broken) : (Canonical(url), null);
    }

    /// <summary>The rule an absolute URL breaks, or null: http or https, no user name or password, port 80 or 443, at most 2,048 characters.</summary>
    public static string? Broken(Uri url) =>
        !url.IsAbsoluteUri ? "not an absolute URL"
        : url.Scheme is not ("http" or "https") ? "not http or https"
        : url.UserInfo.Length > 0 ? "a user name or password in the URL"
        : url.Port is not (80 or 443) ? "a port other than 80 or 443"
        : url.AbsoluteUri.Length > MaxLength ? $"over {MaxLength} characters"
        : null;

    /// <summary>Lower-case scheme and host (an international name as punycode), no default port, no fragment, no utm_* parameter.</summary>
    public static string Canonical(Uri url)
    {
        var query = string.Join('&', url.Query.TrimStart('?').Split('&')
            .Where(p => p.Length > 0 && !p.StartsWith("utm_", StringComparison.OrdinalIgnoreCase)));
        var host = url.HostNameType == UriHostNameType.IPv6 ? url.Host : url.IdnHost;
        return $"{url.Scheme}://{host}{(url.IsDefaultPort ? "" : ":" + url.Port)}{url.AbsolutePath}{(query.Length > 0 ? "?" + query : "")}";
    }

    /// <summary>The canonical URL's whole SHA-256 as 64 lower-case hex digits: the page id, and its persons' WEB: key.</summary>
    public static string PageId(string canonical) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(canonical)));

    /// <summary>Whether <paramref name="text"/> has the shape of a page id: 64 lower-case hex digits, nothing else.</summary>
    public static bool IsPageId(string? text) => text is { Length: 64 } && text.All(char.IsAsciiHexDigitLower);
}

/// <summary>
/// The URLs one request gives for one Case's pages (pageUrls, external-sources.md#received-url-source-2): taken only whole, at
/// most <see cref="Max"/> and each meeting the rules of <see cref="PageUrl.Read"/>. A list that breaks them names what it breaks,
/// never a URL: <see cref="TooMany"/>, or each URL by its place in the list and the rule.
/// </summary>
public sealed record PageUrls(IReadOnlyList<string> Canonical, IReadOnlyList<BrokenPageUrl> Broken, bool TooMany)
{
    /// <summary>The most URLs one Case takes: the most page ids one read with a wait takes, so its job reads all its pages in
    /// one wait (500, as many as one readUrls request takes).</summary>
    public const int Max = IReceivedPages.MaxWaitedPageIds;

    public static readonly PageUrls None = new([], [], false);

    /// <summary>Whether the request's URLs can be taken: none broken, not too many.</summary>
    public bool Taken => !TooMany && Broken.Count == 0;

    /// <summary>Each URL's canonical form, in the order given, or what the list breaks; none given is <see cref="None"/>.</summary>
    public static PageUrls Read(IReadOnlyList<string?>? urls)
    {
        if (urls is not { Count: > 0 }) return None;
        if (urls.Count > Max) return new([], [], true);
        var read = urls.Select(PageUrl.Read).ToList();
        return new([.. read.Where(r => r.Canonical is not null).Select(r => r.Canonical!)],
            [.. read.Select((r, i) => (r.Broken, i)).Where(x => x.Broken is not null).Select(x => new BrokenPageUrl(x.i, x.Broken!))], false);
    }
}

/// <summary>A URL of a request that breaks a page-URL rule: its place in the list (from 0) and the rule, never the URL.</summary>
public sealed record BrokenPageUrl(int Index, string Rule);

/// <summary>Why a page was not read (the page's <c>problem</c>; kind PAGE_PROBLEM in /api/codes).</summary>
public static class PageProblems
{
    public const string UrlNotAllowed = "URL_NOT_ALLOWED";
    public const string RobotsDisallowed = "ROBOTS_DISALLOWED";
    public const string RobotsUnavailable = "ROBOTS_UNAVAILABLE";
    public const string UnsupportedMediaType = "UNSUPPORTED_MEDIA_TYPE";
    public const string TooLarge = "TOO_LARGE";
    public const string TooManyRedirects = "TOO_MANY_REDIRECTS";
    public const string NoMainText = "NO_MAIN_TEXT";
    public const string ParseOverBudget = "PARSE_OVER_BUDGET";
    public const string PdfRefused = "PDF_REFUSED";
    public const string TextTooLong = "TEXT_TOO_LONG";
    public const string Unreachable = "UNREACHABLE";

    public static string HttpStatus(int status) => $"HTTP_STATUS:{status}";
}

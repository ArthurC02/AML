namespace Aml.Core.PublicTextReading.Pages;

/// <summary>Whether the host may be reached is the fetcher's URL guard, on every hop (external-sources.md#received-url-source-2).</summary>
public static class PageUrl
{
    public const int MaxLength = 2048;

    public static (string? Canonical, string? Broken) Read(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return (null, "no URL");
        if (text.Length > MaxLength) return (null, $"over {MaxLength} characters");
        // On Unix a path such as "/a/b" parses as an absolute file URI; it is a path, on every platform.
        if (text.StartsWith('/') || !Uri.TryCreate(text, UriKind.Absolute, out var url)) return (null, "not an absolute URL");
        return Broken(url) is { } broken ? (null, broken) : (Canonical(url), null);
    }

    public static string? Broken(Uri url) =>
        !url.IsAbsoluteUri ? "not an absolute URL"
        : url.Scheme is not ("http" or "https") ? "not http or https"
        : url.UserInfo.Length > 0 ? "a user name or password in the URL"
        : url.Port is not (80 or 443) ? "a port other than 80 or 443"
        : Held(url) is not { } canonical ? "a host that is no host name"
        : Math.Max(url.AbsoluteUri.Length, canonical.Length) > MaxLength ? $"over {MaxLength} characters"
        : null;

    // Mapping a host to ASCII may give what no host can hold (a full-width space, slash or per cent sign): the canonical text
    // must be a URL that gives itself again.
    private static string? Held(Uri url)
    {
        try
        {
            var canonical = Canonical(url);
            return Uri.TryCreate(canonical, UriKind.Absolute, out var again) && Canonical(again) == canonical ? canonical : null;
        }
        catch (UriFormatException)
        {
            return null;
        }
    }

    public static string Canonical(Uri url)
    {
        var query = string.Join('&', (url.Query.Length > 0 ? url.Query[1..] : "").Split('&')
            .Where(p => p.Length > 0 && !p.StartsWith("utm_", StringComparison.OrdinalIgnoreCase)));
        var host = url.HostNameType == UriHostNameType.IPv6 ? url.Host : url.IdnHost.TrimEnd('.');
        return $"{url.Scheme}://{host}{(url.IsDefaultPort ? "" : ":" + url.Port)}{url.AbsolutePath}{(query.Length > 0 ? "?" + query : "")}";
    }
}

/// <summary>Kind PAGE_PROBLEM in /api/v1/codes.</summary>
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

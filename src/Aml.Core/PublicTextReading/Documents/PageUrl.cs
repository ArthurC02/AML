using System.Text.RegularExpressions;

namespace Aml.Core.PublicTextReading.Documents;

public static partial class PageUrl
{
    public const int MaxLength = 2048;

    private static readonly string[] SharingParts = ["fbclid", "gclid"], SameSitePrefixes = ["www.", "m."];

    public static (string? Canonical, string? Broken) Read(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return (null, PageUrlWords.NoUrl);
        if (text.Length > MaxLength) return (null, PageUrlWords.TooLong);
        if (text.StartsWith('/') || !Uri.TryCreate(text, UriKind.Absolute, out var url)) return (null, PageUrlWords.NotAbsolute);
        return Broken(url) is { } broken ? (null, broken) : (Canonical(url), null);
    }

    public static string? Broken(Uri url)
    {
        if (!url.IsAbsoluteUri) return PageUrlWords.NotAbsolute;
        if (url.Scheme is not ("http" or "https")) return PageUrlWords.NotHttp;
        if (url.UserInfo.Length > 0) return PageUrlWords.UserInfo;
        if (url.Port is not (80 or 443)) return PageUrlWords.OtherPort;
        if (Held(url) is not { } canonical) return PageUrlWords.NoHostName;
        return Math.Max(url.AbsoluteUri.Length, canonical.Length) > MaxLength ? PageUrlWords.TooLong : null;
    }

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
        var query = QueryWithout(url, part => part.StartsWith("utm_", StringComparison.OrdinalIgnoreCase));
        var host = url.HostNameType == UriHostNameType.IPv6 ? url.Host : url.IdnHost.TrimEnd('.');
        return $"{url.Scheme}://{host}{(url.IsDefaultPort ? "" : ":" + url.Port)}{url.AbsolutePath}{(query.Length > 0 ? "?" + query : "")}";
    }

    private static string QueryWithout(Uri url, Func<string, bool> dropped) =>
        string.Join('&', (url.Query.Length > 0 ? url.Query[1..] : "").Split('&').Where(part => part.Length > 0 && !dropped(part)));

    public static bool SameArticle(string asked, string landed) => Article(asked) is { } article && article == Article(landed);

    private static (string Host, string Path, string Query)? Article(string text)
    {
        if (Read(text).Canonical is not { } canonical) return null;
        var url = new Uri(canonical);
        var host = SameSitePrefixes.FirstOrDefault(p => url.Host.StartsWith(p, StringComparison.Ordinal)) is { } prefix ? url.Host[prefix.Length..] : url.Host;
        var path = url.AbsolutePath.TrimEnd('/');
        var query = QueryWithout(url, part => SharingParts.Contains(part.Split('=')[0], StringComparer.OrdinalIgnoreCase));
        return path.Length + query.Length == 0 ? null : (host, InOneCase(path), InOneCase(query));
    }

    private static string InOneCase(string escaped) => Escape().Replace(escaped, octet => octet.Value.ToUpperInvariant());

    [GeneratedRegex("%[0-9A-Fa-f]{2}")]
    private static partial Regex Escape();
}

public static class DocumentProblems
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

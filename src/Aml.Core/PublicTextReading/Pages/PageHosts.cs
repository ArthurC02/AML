using System.Globalization;

namespace Aml.Core.PublicTextReading.Pages;

/// <summary>The configured list of the hosts a page the grounding search finds may be on (external-sources.md#grounding-search-source-3, filtering).</summary>
public static class PageHosts
{
    /// <summary>".example.com" allows every host under it, not example.com itself; null when it is no host name.</summary>
    public static string? Entry(string entry)
    {
        var e = entry.Trim().TrimEnd('.');
        var suffix = e.StartsWith('.');
        var host = suffix ? e[1..] : e;
        if (host.Length == 0 || System.Net.IPAddress.TryParse(host, out _)) return null;
        string ascii;
        try
        {
            ascii = new IdnMapping { UseStd3AsciiRules = true }.GetAscii(host).ToLowerInvariant();
        }
        catch (ArgumentException)
        {
            return null;
        }
        var labels = ascii.Split('.');
        if (ascii.Length > 253 || labels.Any(l => l.Length is 0 or > 63) || System.Net.IPAddress.TryParse(ascii, out _)) return null;
        if (suffix && (labels.Length < 2 || PublicSuffixes.Contains("." + ascii, StringComparer.Ordinal))) return null;
        return (suffix ? "." : "") + ascii;
    }

    /// <summary>Every company under these would be allowed; a government suffix such as .gov.tw is allowed as written.</summary>
    public static readonly IReadOnlyList<string> PublicSuffixes = [".com.tw", ".co.uk", ".com.cn", ".com.hk", ".co.jp"];

    /// <summary>The one test for a search result's URL and a found page's final URL.</summary>
    public static bool Allowed(string url, IReadOnlyCollection<string> entries)
    {
        if (PageUrl.Read(url).Canonical is not { } canonical) return false;
        var uri = new Uri(canonical);
        if (uri.HostNameType is not UriHostNameType.Dns) return false;
        return entries.Any(e => e.StartsWith('.') ? uri.Host.EndsWith(e, StringComparison.Ordinal) : uri.Host == e);
    }
}

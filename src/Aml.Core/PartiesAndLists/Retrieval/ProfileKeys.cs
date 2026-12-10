using Aml.Core.SharedKernel;

namespace Aml.Core.PartiesAndLists.Retrieval;

/// <summary>Routes take the ID, responses carry both; WEB: is a received page's person or firm (external-sources.md#common-path).</summary>
public static class ProfileKeys
{
    public const string Prefix = "DJ:";

    private static readonly string[] Namespaces = [Prefix, WebKeys.Prefix];

    /// <summary>The namespace is matched in any case (dj:123).</summary>
    public static string IdOf(string key) =>
        Namespaces.FirstOrDefault(n => key.StartsWith(n, StringComparison.OrdinalIgnoreCase)) is { } n ? key[n.Length..] : key;

    /// <summary>DJ: when the ID names no namespace; dj:123 → DJ:123.</summary>
    public static string KeyOf(string id) =>
        (Namespaces.FirstOrDefault(n => id.StartsWith(n, StringComparison.OrdinalIgnoreCase)) ?? Prefix) + IdOf(id);

    public static bool IsWeb(string key) => key.StartsWith(WebKeys.Prefix, StringComparison.OrdinalIgnoreCase);

    public static string PageFirmKey(string pageId, int n) => $"{WebKeys.Prefix}{pageId}-F{n.ToString(System.Globalization.CultureInfo.InvariantCulture)}";

    public static bool IsPageFirm(string key) =>
        IsWeb(key) && key.LastIndexOf("-F", StringComparison.OrdinalIgnoreCase) is var at && at > WebKeys.Prefix.Length
        && key.Length > at + 2 && key.AsSpan(at + 2).IndexOfAnyExceptInRange('0', '9') < 0;
}

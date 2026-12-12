using System.Text.RegularExpressions;
using AngleSharp.Dom;
using AngleSharp.Html.Dom;

namespace Aml.Infra.SharedKernel.Html;

internal static partial class HiddenContent
{
    public static bool Is(IElement e) =>
        e.LocalName is "script" or "style" or "head" or "template" or "noscript" or "button"
        || e.HasAttribute("hidden")
        || e is IHtmlInputElement { Type: "hidden" or "button" or "submit" or "reset" or "image" }
        || (e.GetAttribute("style") is { } style && HiddenStyle().IsMatch(style));

    [GeneratedRegex(@"display\s*:\s*none|visibility\s*:\s*hidden", RegexOptions.IgnoreCase)]
    private static partial Regex HiddenStyle();
}

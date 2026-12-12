using System.Globalization;
using Aml.Core.SharedKernel;

namespace Aml.Core.PartiesAndLists;

/// <summary>A Profile's key: its namespace, DJ: for a list Profile or WEB: for a received page's person or firm, then its id
/// (external-sources.md#common-path). Routes take the id, responses carry both. Ordered as its text, ordinally.
/// default(ProfileKey) names no Profile: it equals no key made here, and writing it throws.</summary>
public readonly record struct ProfileKey : IComparable<ProfileKey>
{
    private const string List = "DJ:";
    private const string FirmMark = "-F";

    private readonly string? text;

    private ProfileKey(string text) => this.text = text;

    private string Text => text ?? throw new InvalidOperationException("default(ProfileKey) names no Profile.");

    /// <summary>A key or an id: the namespace is matched in any case (dj:123 → DJ:123); an id that names none is a list key.</summary>
    public static ProfileKey Of(string keyOrId) =>
        keyOrId.StartsWith(WebKeys.Prefix, StringComparison.OrdinalIgnoreCase) ? new(WebKeys.Prefix + keyOrId[WebKeys.Prefix.Length..])
        : keyOrId.StartsWith(List, StringComparison.OrdinalIgnoreCase) ? new(List + keyOrId[List.Length..])
        : new(List + keyOrId);

    /// <summary>The key of the n-th FIRM party a page's judgment names.</summary>
    public static ProfileKey PageFirm(string pageId, int n) => new($"{WebKeys.Prefix}{pageId}{FirmMark}{n.ToString(CultureInfo.InvariantCulture)}");

    public string Id => Text[(IsWeb ? WebKeys.Prefix : List).Length..];

    public bool IsWeb => Text.StartsWith(WebKeys.Prefix, StringComparison.Ordinal);

    public bool IsPageFirm =>
        IsWeb && Text.LastIndexOf(FirmMark, StringComparison.OrdinalIgnoreCase) is var at && at > WebKeys.Prefix.Length
        && Text.Length > at + FirmMark.Length && Text.AsSpan(at + FirmMark.Length).IndexOfAnyExceptInRange('0', '9') < 0;

    public int CompareTo(ProfileKey other) => string.CompareOrdinal(text, other.text);

    public static bool operator <(ProfileKey left, ProfileKey right) => left.CompareTo(right) < 0;

    public static bool operator <=(ProfileKey left, ProfileKey right) => left.CompareTo(right) <= 0;

    public static bool operator >(ProfileKey left, ProfileKey right) => left.CompareTo(right) > 0;

    public static bool operator >=(ProfileKey left, ProfileKey right) => left.CompareTo(right) >= 0;

    public override string ToString() => Text;
}

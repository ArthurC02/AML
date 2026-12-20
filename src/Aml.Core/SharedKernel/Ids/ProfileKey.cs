using System.Globalization;

namespace Aml.Core.SharedKernel.Ids;

/// <summary>A Profile's key: its namespace, DJ: for a list Profile or WEB: for a received page's person or firm, then its id
/// (external-sources.md#common-path). Routes take the id, responses carry both. Ordered as its text, ordinally.
/// default(ProfileKey) names no Profile: it equals no key made here, and writing it throws.</summary>
public readonly record struct ProfileKey : IComparable<ProfileKey>
{
    private const string List = "DJ:";
    private const string Web = "WEB:";
    private const string FirmMark = "-F";

    private readonly string? text;

    private ProfileKey(string text) => this.text = text;

    private string Text => text ?? throw new InvalidOperationException("default(ProfileKey) names no Profile.");

    /// <summary>A key or an id: the namespace is matched in any case (dj:123 → DJ:123); an id that names none is a list key.</summary>
    public static ProfileKey Of(string keyOrId) =>
        keyOrId.StartsWith(Web, StringComparison.OrdinalIgnoreCase) ? new(Web + keyOrId[Web.Length..])
        : keyOrId.StartsWith(List, StringComparison.OrdinalIgnoreCase) ? new(List + keyOrId[List.Length..])
        : new(List + keyOrId);

    public static ProfileKey Of(ProfileId id) => Of(id.Value);

    /// <summary>The key of the n-th person a page's reading lists, n from 1 in the page's order.</summary>
    public static ProfileKey PagePerson(PageId pageId, int n) => new($"{Web}{pageId}-{n.ToString(CultureInfo.InvariantCulture)}");

    /// <summary>The key of the n-th FIRM party a page's judgment names.</summary>
    public static ProfileKey PageFirm(PageId pageId, int n) => new($"{Web}{pageId}{FirmMark}{n.ToString(CultureInfo.InvariantCulture)}");

    public ProfileId Id => new(Text[(IsWeb ? Web : List).Length..]);

    public bool IsWeb => Text.StartsWith(Web, StringComparison.Ordinal);

    public bool IsPageFirm =>
        IsWeb && Text.LastIndexOf(FirmMark, StringComparison.OrdinalIgnoreCase) is var at && at > Web.Length
        && Text.Length > at + FirmMark.Length && Text.AsSpan(at + FirmMark.Length).IndexOfAnyExceptInRange('0', '9') < 0;

    public int CompareTo(ProfileKey other) => string.CompareOrdinal(text, other.text);

    public static bool operator <(ProfileKey left, ProfileKey right) => left.CompareTo(right) < 0;

    public static bool operator <=(ProfileKey left, ProfileKey right) => left.CompareTo(right) <= 0;

    public static bool operator >(ProfileKey left, ProfileKey right) => left.CompareTo(right) > 0;

    public static bool operator >=(ProfileKey left, ProfileKey right) => left.CompareTo(right) >= 0;

    public override string ToString() => Text;
}

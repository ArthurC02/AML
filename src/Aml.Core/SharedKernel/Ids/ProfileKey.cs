using System.Globalization;

namespace Aml.Core.SharedKernel.Ids;

/// <summary>A Profile's key: its namespace, DJ: for a list Profile or a public document's (<see cref="DocumentKeys"/>) for a person
/// or firm the document names, then its id (external-sources.md#common-path). Routes take the id, responses carry both. Ordered as
/// its text, ordinally. default(ProfileKey) names no Profile: it equals no key made here, and writing it throws.</summary>
public readonly record struct ProfileKey : IComparable<ProfileKey>
{
    private const string List = "DJ:";
    private const string FirmMark = "-F";

    private static readonly string[] Namespaces = [DocumentKeys.Web, DocumentKeys.Court, List];

    private readonly string? text;

    private ProfileKey(string text) => this.text = text;

    private string Text => text ?? throw new InvalidOperationException("default(ProfileKey) names no Profile.");

    private string Namespace => NamespaceOf(Text)!;

    private static string? NamespaceOf(string text) => Array.Find(Namespaces, n => text.StartsWith(n, StringComparison.OrdinalIgnoreCase));

    /// <summary>A key or an id: the namespace is matched in any case (dj:123 → DJ:123); an id that names none is a list key.</summary>
    public static ProfileKey Of(string keyOrId) =>
        new(NamespaceOf(keyOrId) is { } space ? space + keyOrId[space.Length..] : List + keyOrId);

    public static ProfileKey Of(ProfileId id) => Of(id.Value);

    /// <summary>The key of the n-th person a document's reading lists, n from 1 in the document's order.</summary>
    public static ProfileKey PagePerson(PageId pageId, int n, JudgmentId? judgmentId = null) => new($"{DocumentKeys.Of(pageId, judgmentId)}-{n.ToString(CultureInfo.InvariantCulture)}");

    /// <summary>The key of the n-th FIRM party a document's page judgment names.</summary>
    public static ProfileKey PageFirm(PageId pageId, int n, JudgmentId? judgmentId = null) => new($"{DocumentKeys.Of(pageId, judgmentId)}{FirmMark}{n.ToString(CultureInfo.InvariantCulture)}");

    public ProfileId Id => new(Text[Namespace.Length..]);

    /// <summary>Of a person or firm a public document names, a web page or a court judgment; else a list Profile's.</summary>
    public bool IsOfDocument => Namespace != List;

    public bool IsJudgment => Namespace == DocumentKeys.Court;

    public bool IsPageFirm =>
        IsOfDocument && Text.LastIndexOf(FirmMark, StringComparison.OrdinalIgnoreCase) is var at && at > Namespace.Length
        && Text.Length > at + FirmMark.Length && Text.AsSpan(at + FirmMark.Length).IndexOfAnyExceptInRange('0', '9') < 0;

    public int CompareTo(ProfileKey other) => string.CompareOrdinal(text, other.text);

    public static bool operator <(ProfileKey left, ProfileKey right) => left.CompareTo(right) < 0;

    public static bool operator <=(ProfileKey left, ProfileKey right) => left.CompareTo(right) <= 0;

    public static bool operator >(ProfileKey left, ProfileKey right) => left.CompareTo(right) > 0;

    public static bool operator >=(ProfileKey left, ProfileKey right) => left.CompareTo(right) >= 0;

    public override string ToString() => Text;
}

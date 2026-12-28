using System.Globalization;

namespace Aml.Core.SharedKernel.Ids;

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

    public static ProfileKey Of(string keyOrId) =>
        new(NamespaceOf(keyOrId) is { } space ? space + keyOrId[space.Length..] : List + keyOrId);

    public static ProfileKey Of(ProfileId id) => Of(id.Value);

    public static ProfileKey DocumentPerson(DocumentId documentId, int ordinal, JudgmentId? judgmentId = null) =>
        new($"{DocumentKeys.Of(documentId, judgmentId)}-{ordinal.ToString(CultureInfo.InvariantCulture)}");

    public static ProfileKey DocumentFirm(DocumentId documentId, int ordinal, JudgmentId? judgmentId = null) =>
        new($"{DocumentKeys.Of(documentId, judgmentId)}{FirmMark}{ordinal.ToString(CultureInfo.InvariantCulture)}");

    public ProfileId Id => new(Text[Namespace.Length..]);

    public bool IsOfDocument => Namespace != List;

    public bool IsJudgment => Namespace == DocumentKeys.Court;

    public bool IsDocumentFirm =>
        IsOfDocument && Text.LastIndexOf(FirmMark, StringComparison.OrdinalIgnoreCase) is var at && at > Namespace.Length
        && Text.Length > at + FirmMark.Length && Text.AsSpan(at + FirmMark.Length).IndexOfAnyExceptInRange('0', '9') < 0;

    public int CompareTo(ProfileKey other) => string.CompareOrdinal(text, other.text);

    public static bool operator <(ProfileKey left, ProfileKey right) => left.CompareTo(right) < 0;

    public static bool operator <=(ProfileKey left, ProfileKey right) => left.CompareTo(right) <= 0;

    public static bool operator >(ProfileKey left, ProfileKey right) => left.CompareTo(right) > 0;

    public static bool operator >=(ProfileKey left, ProfileKey right) => left.CompareTo(right) >= 0;

    public override string ToString() => Text;
}

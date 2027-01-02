using Aml.Core.PublicTextReading.Sentences;
using Aml.Core.SharedKernel.TextCleaning;

namespace Aml.Core.PublicTextReading.NamedPersons;

public enum NewsPartyRole { Suspect, Victim, Witness, Official }

internal static class NewsRoles
{
    internal static (string Role, string Written)? RoleBefore(WrittenText text, int at)
    {
        if ((WordBefore(text.Read, at, Roles) ?? HeadingTitleBefore(text.Read, at)) is not { } role) return null;
        return (role, text.ReadsAsWritten ? role : TextSpacing.RemoveWhiteSpace(text.Written[Math.Max(0, at - HeadingLength)..at])[^role.Length..]);
    }

    internal static readonly string[] HeadingTitles = ["檢察官", "書記官", "辯護人", "被告", "法官"];

    internal const string HeadingSpace = @"[^\S\r\n]{0,4}";

    private const int HeadingLength = 4 * (1 + 4);

    private static string? HeadingTitleBefore(string text, int at)
    {
        var before = text[Math.Max(0, at - HeadingLength)..at];
        var line = TextSpacing.RemoveWhiteSpace(before[(before.AsSpan().LastIndexOfAny('\r', '\n') + 1)..]);
        return WordBefore(line, line.Length, HeadingTitles);
    }

    internal static string? WordBefore(string text, int at, string[] words)
    {
        var before = text.AsSpan(0, at);
        if (SentenceText.EndingWord(before, words) is not { } word) return null;
        return before.Length > word.Length && before[^(word.Length + 1)] == FormerMark ? FormerMark + word : word;
    }

    internal const char FormerMark = '前';

    private const string Witness = "證人";

    private static readonly (string Role, string[] Kinds)[] AnonymousKinds =
        [("嫌犯", ["嫌", "嫌犯", "嫌疑人"]), ("被告", ["被告"]), ("董事長", ["董", "董事長"]), ("負責人", ["負責人"]), ("員警", ["員警"])];

    internal static readonly Dictionary<string, string> AnonymousRoles =
        AnonymousKinds.SelectMany(r => r.Kinds.Select(k => (Kind: k, r.Role))).ToDictionary(x => x.Kind, x => x.Role, StringComparer.Ordinal);

    internal static readonly string[] Roles =
    [
        "犯罪嫌疑人", "主任檢察官", "共同被告", "立法委員", "副董事長", "嫌疑人", "檢察官", "書記官", "審判長", "辯護人", "董事長", "總經理", "負責人", "執行長",
        "監察人", "被害人", "告訴人", "業務員", "被告人", "被告", "嫌犯", "犯嫌", "法官", "律師", "董事", "會計", "立委", "議員", "市長", "縣長",
        "鄉長", "里長", "部長", "局長", "處長", "署長", "院長", "主任", "警員", "員警", "警官", "證人", "理專", "經理", "主管",
    ];

    private static readonly HashSet<string> SuspectRoles = new(["犯罪嫌疑人", "被告", "被告人", "共同被告", "嫌犯", "犯嫌", "嫌疑人"], StringComparer.Ordinal);
    private static readonly HashSet<string> VictimRoles = new(["被害人", "告訴人"], StringComparer.Ordinal);
    private static readonly HashSet<string> OfficialRoles = new(["主任檢察官", "檢察官", "書記官", "審判長", "法官", "律師", "辯護人", "警員", "員警", "警官"], StringComparer.Ordinal);

    internal static NewsPartyRole? Party(IReadOnlyList<string> roles) => roles.Min(PartyOf);

    internal static NewsPartyRole? PartyOf(string role)
    {
        var plain = role.TrimStart(FormerMark);
        if (SuspectRoles.Contains(plain)) return NewsPartyRole.Suspect;
        if (VictimRoles.Contains(plain)) return NewsPartyRole.Victim;
        if (plain == Witness) return NewsPartyRole.Witness;
        return OfficialRoles.Contains(role) ? NewsPartyRole.Official : null;
    }
}

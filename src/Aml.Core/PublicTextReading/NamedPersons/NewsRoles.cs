using Aml.Core.PublicTextReading.Sentences;

namespace Aml.Core.PublicTextReading.NamedPersons;

public enum NewsParty { Suspect, Victim, Witness, Official }

/// <summary>A person's role words in a news text and the party they give (watchlist-and-adverse-information.md#news-digest).</summary>
internal static class NewsRoles
{
    internal static string? RoleBefore(string text, int at) => WordBefore(text, at, Roles) ?? HeadingTitleBefore(text, at);

    // 律師 is none of them: across a space it belongs to the name before it (李四律師　張三).
    internal static readonly string[] HeadingTitles = ["檢察官", "書記官", "辯護人", "被告", "法官"];

    /// <summary>The white space between a heading title's characters and before the name, on one line.</summary>
    internal const string HeadingSpace = @"[^\S\r\n]{0,4}";

    // A 前 and three characters, each with its white space.
    private const int HeadingLength = 4 * (1 + 4);

    private static string? HeadingTitleBefore(string text, int at)
    {
        var before = text[Math.Max(0, at - HeadingLength)..at];
        var line = SentenceText.Compact(before[(before.AsSpan().LastIndexOfAny('\r', '\n') + 1)..]);
        return WordBefore(line, line.Length, HeadingTitles);
    }

    /// <summary>The first of the words that ends the text before at, with a 前 written before it.</summary>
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

    // Longest first.
    internal static readonly string[] Roles =
    [
        "主任檢察官", "共同被告", "立法委員", "副董事長", "嫌疑人", "檢察官", "書記官", "審判長", "辯護人", "董事長", "總經理", "負責人", "執行長",
        "監察人", "被害人", "告訴人", "業務員", "被告", "嫌犯", "犯嫌", "法官", "律師", "董事", "會計", "立委", "議員", "市長", "縣長",
        "鄉長", "里長", "部長", "局長", "處長", "署長", "院長", "主任", "警員", "員警", "警官", "證人", "理專", "經理", "主管",
    ];

    internal static bool EndsWithRoleWord(ReadOnlySpan<char> text) => SentenceText.EndsWithAny(text, Roles);

    private static readonly HashSet<string> SuspectRoles = new(["被告", "共同被告", "嫌犯", "犯嫌", "嫌疑人"], StringComparer.Ordinal);
    private static readonly HashSet<string> VictimRoles = new(["被害人", "告訴人"], StringComparer.Ordinal);
    private static readonly HashSet<string> OfficialRoles = new(["主任檢察官", "檢察官", "書記官", "審判長", "法官", "律師", "辯護人", "警員", "員警", "警官"], StringComparer.Ordinal);

    /// <summary>The strongest of the roles' parties, in <see cref="NewsParty"/>'s order; no one is a suspect by default.</summary>
    internal static NewsParty? Party(IReadOnlyList<string> roles) => roles.Min(PartyOf);

    // A former judge or lawyer (前法官) is no official of the matter reported, and may be its suspect.
    internal static NewsParty? PartyOf(string role)
    {
        var plain = role.TrimStart(FormerMark);
        if (SuspectRoles.Contains(plain)) return NewsParty.Suspect;
        if (VictimRoles.Contains(plain)) return NewsParty.Victim;
        if (plain == Witness) return NewsParty.Witness;
        return OfficialRoles.Contains(role) ? NewsParty.Official : null;
    }
}

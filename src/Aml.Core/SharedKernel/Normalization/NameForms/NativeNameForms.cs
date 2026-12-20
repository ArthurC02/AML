using System.Text.RegularExpressions;

namespace Aml.Core.SharedKernel.Normalization.NameForms;

/// <summary>The form of a native (CJK) name: its surname, an anonymised form, a complete name.</summary>
internal static partial class NativeNameForms
{
    // 姓 marks an anonymised form only right after the surname; elsewhere it is a given-name character.
    internal static bool NamesNobody(string name) =>
        NameComparison.HasMask(name) || CjkText.IsMasked(name) || AnonymisedSurname(name) is not null
        || name.IndexOf(SurnameMark, StringComparison.Ordinal) == Surname(name).Length;

    private const char SurnameMark = '姓';

    internal static bool IsCompleteNativeName(string name) =>
        !NamesNobody(name) && NameComparison.NameKey(name).EnumerateRunes().All(CjkText.IsHanIdeograph);

    // ponytail: the compound list is the ones seen in Taiwan (內政部 statistics) plus the classical ones.
    internal static string Surname(string name) =>
        name.Length >= 3 && CompoundSurnames.Contains(name[..2]) ? name[..2] : name[..1];

    // Any character may be the surname: the name is already known to be a person's.
    internal static string? AnonymisedSurname(string name) =>
        Anonymised().Match(name) is { Success: true, Index: 0 } m && m.Length == name.Length ? m.Groups["surname"].Value
        : name.Length >= 2 && name[^1] == SurnameMark && (name.Length == 2 || CompoundSurnames.Contains(name[..^1])) ? name[..^1] : null;

    internal static readonly HashSet<string> CompoundSurnames = new(
        ["張簡", "歐陽", "范姜", "周黃", "江謝", "張廖", "司馬", "諸葛", "上官", "司徒", "東方", "夏侯", "皇甫", "公孫", "令狐", "慕容"], StringComparer.Ordinal);

    [GeneratedRegex(@"(?<surname>張簡|歐陽|范姜|周黃|江謝|張廖|\p{IsCJKUnifiedIdeographs})(?:(?<named>姓)(?<kind>男子|女子|男童|女童|少年|少女|嫌犯|嫌疑人|被告|婦人|老翁|負責人|董事長|業者|員警|移工|商人|男|女)|(?<kind>男|女|嫌|翁|婦|某|董|童))")]
    internal static partial Regex Anonymised();
}

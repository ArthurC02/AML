using Aml.Core.SharedKernel.TextCleaning;

namespace Aml.Core.SharedKernel.Normalization;

public enum FlagValue { Missing, Yes, No, Unparseable }

public static class SourceValues
{
    private static readonly HashSet<string> FlagYes = new(StringComparer.OrdinalIgnoreCase) { "是", "✓", "✔", "☑", "V", "Y", "Yes", "TRUE", "1", "checked", "on" };
    private static readonly HashSet<string> FlagNo = new(StringComparer.OrdinalIgnoreCase) { "否", "不是", "X", "✗", "×", "N", "No", "FALSE", "0", "unchecked", "off", "☐" };
    private static readonly HashSet<string> FlagMissing = new(StringComparer.OrdinalIgnoreCase) { "N/A", "NA" };

    private static readonly HashSet<string> Placeholders = new(StringComparer.OrdinalIgnoreCase)
    {
        "-", "--", "–", "—", "未提供", "未記載", "不詳", "無", "N/A", "NA", "n.a.", "none", "null", "unknown",
        "not available", "0", "00000000", "1900-01-01", "0001-01-01", "9999-12-31",
    };

    public static FlagValue Flag(string? raw) => raw?.Trim() switch
    {
        null or "" => FlagValue.Missing,
        var v when IsDash(v) => FlagValue.Missing,
        var v when FlagMissing.Contains(v) => FlagValue.Missing,
        var v when FlagYes.Contains(v) => FlagValue.Yes,
        var v when FlagNo.Contains(v) => FlagValue.No,
        _ => FlagValue.Unparseable,
    };

    public static Gender? Gender(string? raw) =>
        TextFolding.Nfkc(NullIfPlaceholder(raw) ?? "").ToUpperInvariant() switch
        {
            "男" or "男性" or "M" or "MALE" => SharedKernel.Gender.Male,
            "女" or "女性" or "F" or "FEMALE" => SharedKernel.Gender.Female,
            _ => null,
        };

    public static string? NullIfPlaceholder(string? s) =>
        string.IsNullOrWhiteSpace(s) || IsPlaceholder(s) ? null : s.Trim();

    public static bool HasValue(string? s) => NullIfPlaceholder(s) is not null;

    public static bool IsPlaceholder(string s) => Placeholders.Contains(TextFolding.Nfkc(s).Trim());

    public static bool IsDash(string s) => s.Trim() is "-" or "–" or "—" or "－";

    public static bool IsPlaceholderNameWord(string s) =>
        TextFolding.Nfkc(s).Trim().ToUpperInvariant() is "NA" or "NULL" or "NONE";
}

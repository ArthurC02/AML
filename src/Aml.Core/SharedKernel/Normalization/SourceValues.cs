using System.Text.RegularExpressions;
using Aml.Core.SharedKernel.TextCleaning;

namespace Aml.Core.SharedKernel.Normalization;

public enum FlagValue { Missing, Yes, No, Unparseable }

public static partial class SourceValues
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

    public static string? Country(string raw) => CountryValues(raw) is ([var code], false) ? code.Alpha2 : null;

    public static (IReadOnlyList<CountryCode> Codes, bool Ambiguous) CountryValues(string? raw, bool strict = false) =>
        NullIfPlaceholder(raw) is { } cell && NullIfPlaceholder(WithoutLabel(cell)) is { } value ? ReadCountries(value, strict) : ([], false);

    private static string WithoutLabel(string cell) =>
        NotAvailable().Replace(CountryLabel().Replace(TextFolding.Nfkc(cell.Replace('，', ';')), "").Trim(), "NA");

    private static (IReadOnlyList<CountryCode> Codes, bool Ambiguous) ReadCountries(string value, bool strict)
    {
        var whole = ReadCountry(value, strict);
        if (whole.Ambiguous) return ReadPieces(value, strict);
        return (whole.Code is { } code ? [code] : [], false);
    }

    private static (IReadOnlyList<CountryCode> Codes, bool Ambiguous) ReadPieces(string value, bool strict)
    {
        var read = value.Split(['、', ';', '/'], StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries).SelectMany(piece => ReadPiece(piece, strict)).ToList();
        var codes = read.Select(r => r.Code).OfType<CountryCode>().Distinct().ToList();
        return (codes, read.Exists(r => r.Ambiguous) || codes.Count == 0 && value.All(c => c is ',' or '、' or ';' or '/'));
    }

    private static List<(CountryCode? Code, bool Ambiguous)> ReadPiece(string piece, bool strict)
    {
        var whole = ReadCountry(piece, strict);
        return whole.Ambiguous && ReadParts(piece, strict) is { Count: > 1 } parts && parts.All(p => !p.Ambiguous) && parts.Any(p => p.Code is not null)
            ? parts : [whole];
    }

    private static List<(CountryCode? Code, bool Ambiguous)> ReadParts(string piece, bool strict) =>
        [.. piece.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries).Select(part => ReadCountry(part, strict))];

    internal static IReadOnlyList<CountryCode> TypedCountries(string raw) =>
        CountryCode.Of(raw.Trim()) is { } typed ? [typed] : CountryValues(raw).Codes;

    internal static CountryCode? IdentifierCountry(string raw)
    {
        if (CountryCode.Of(raw.Trim()) is { } typed) return typed;
        return CountryValues(raw, strict: true) is ([var code], false) ? code : null;
    }

    private static (CountryCode? Code, bool Ambiguous) ReadCountry(string value, bool strict)
    {
        if (NullIfPlaceholder(value) is null) return (null, false);
        if (BracketedCountry().Match(value) is { Success: true } m) return ReadBracketed(m.Groups[1].Value, m.Groups[2].Value, strict);
        return !value.Equals("NO", StringComparison.OrdinalIgnoreCase) && Countries.Lookup(value) is { } country ? (country, false) : (null, true);
    }

    private static (CountryCode? Code, bool Ambiguous) ReadBracketed(string code, string name, bool strict)
    {
        if (Countries.IsoCode(code) is not { } bracketed) return (null, true);
        if (name.Length == 0) return (bracketed, false);
        if (IsPlaceholder(name)) return (null, false);
        var named = Countries.Lookup(name);
        var agrees = named is null ? !strict : named == bracketed;
        return agrees ? (bracketed, false) : (null, true);
    }

    [GeneratedRegex(@"^(?:國家|國籍|country|nationality)\s*:\s*", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex CountryLabel();

    [GeneratedRegex(@"\bN/A\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex NotAvailable();

    [GeneratedRegex(@"^\[([A-Za-z]{2,3})\]\s*([^,、;/]*)$")]
    private static partial Regex BracketedCountry();

    public static Gender? Gender(string? raw) =>
        NullIfPlaceholder(raw) is { } value && GenderValues.WrittenUpperCase.TryGetValue(TextFolding.Nfkc(value).ToUpperInvariant(), out var g) ? g : null;

    internal static Gender? ComparedGender(Gender? value) => value is SharedKernel.Gender.Male or SharedKernel.Gender.Female ? value : null;

    public static string? NullIfPlaceholder(string? s) =>
        string.IsNullOrWhiteSpace(s) || IsPlaceholder(s) ? null : s.Trim();

    public static bool IsOrganization(string? s) => NullIfPlaceholder(s) is not null;

    public static bool IsPlaceholder(string s) => Placeholders.Contains(TextFolding.Nfkc(s).Trim());

    public static bool IsDash(string s) => s.Trim() is "-" or "–" or "—" or "－";

    public static bool IsPlaceholderNameWord(string s) =>
        TextFolding.Nfkc(s).Trim().ToUpperInvariant() is "NA" or "NULL" or "NONE";
}

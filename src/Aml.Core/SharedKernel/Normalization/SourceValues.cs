using System.Text.RegularExpressions;

namespace Aml.Core.SharedKernel.Normalization;

/// <summary>NO is a value, not unknown.</summary>
public enum FlagValue { Missing, Yes, No, Unparseable }

public static partial class SourceValues
{
    public static FlagValue Flag(string? raw) => raw?.Trim() switch
    {
        null or "" => FlagValue.Missing,
        var v when IsDash(v) => FlagValue.Missing,
        var v when FlagMissing.Contains(v) => FlagValue.Missing,
        var v when FlagYes.Contains(v) => FlagValue.Yes,
        var v when FlagNo.Contains(v) => FlagValue.No,
        _ => FlagValue.Unparseable,
    };

    private static readonly HashSet<string> FlagYes = new(StringComparer.OrdinalIgnoreCase) { "是", "✓", "✔", "☑", "V", "Y", "Yes", "TRUE", "1", "checked", "on" };
    private static readonly HashSet<string> FlagNo = new(StringComparer.OrdinalIgnoreCase) { "否", "不是", "X", "✗", "×", "N", "No", "FALSE", "0", "unchecked", "off", "☐" };
    private static readonly HashSet<string> FlagMissing = new(StringComparer.OrdinalIgnoreCase) { "N/A", "NA" };

    public static string? Country(string raw) => CountryValues(raw) is ([var code], false) ? code : null;

    /// <summary>
    /// The whole cell first (Korea, Republic of), then its pieces; bare NA is a placeholder and bare NO ambiguous here.
    /// <paramref name="strict"/> (a country a deciding rule rests on): [TW] followed by text naming no country is ambiguous.
    /// </summary>
    public static (IReadOnlyList<string> Codes, bool Ambiguous) CountryValues(string? raw, bool strict = false)
    {
        if (NullIfPlaceholder(raw) is not { } value) return ([], false);
        value = CountryLabel().Replace(TextFolding.Nfkc(value.Replace('，', ';')), "").Trim();
        // N/A is one placeholder, not two pieces split on /.
        value = NotAvailable().Replace(value, "NA");
        if (NullIfPlaceholder(value) is null) return ([], false);
        if (ReadCountry(value, strict) is (var whole, false)) return (whole is null ? [] : [whole], false);

        var read = value.Split(['、', ';', '/'], StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries).SelectMany(piece => ReadPiece(piece, strict)).ToList();
        var codes = read.Select(r => r.Code).OfType<string>().Distinct(StringComparer.Ordinal).ToList();
        return (codes, read.Exists(r => r.Ambiguous) || codes.Count == 0 && value.All(c => c is ',' or '、' or ';' or '/'));
    }

    // Split on commas only when every part is a country or a placeholder and one is a country (Taiwan, Japan).
    private static List<(string? Code, bool Ambiguous)> ReadPiece(string piece, bool strict)
    {
        var whole = ReadCountry(piece, strict);
        if (!whole.Ambiguous) return [whole];
        var parts = piece.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries).Select(p => ReadCountry(p, strict)).ToList();
        return parts.Count > 1 && parts.All(p => !p.Ambiguous) && parts.Any(p => p.Code is not null) ? parts : [whole];
    }

    /// <summary>In a typed record an exact upper-case alpha-2 code is that country (NO Norway, NA Namibia).</summary>
    internal static IReadOnlyList<string> TypedCountries(string raw) =>
        Countries.IsAlpha2(raw.Trim()) ? [raw.Trim()] : CountryValues(raw).Codes;

    internal static string? TypedCountry(string raw) =>
        Countries.IsAlpha2(raw.Trim()) ? raw.Trim() : Country(raw);

    internal static string? IdentifierCountry(string raw) =>
        Countries.IsAlpha2(raw.Trim()) ? raw.Trim() : CountryValues(raw, strict: true) is ([var code], false) ? code : null;

    private static (string? Code, bool Ambiguous) ReadCountry(string value, bool strict = false)
    {
        if (NullIfPlaceholder(value) is null) return (null, false);
        if (BracketedCountry().Match(value) is { Success: true } m) return ReadBracketed(m.Groups[1].Value, m.Groups[2].Value, strict);
        if (value.Equals("NO", StringComparison.OrdinalIgnoreCase)) return (null, true);
        var country = Countries.Lookup(value);
        return (country, country is null);
    }

    // [TW] Japan is ambiguous; [TW] followed by a placeholder is no country.
    private static (string? Code, bool Ambiguous) ReadBracketed(string code, string name, bool strict)
    {
        if (Countries.IsoCode(code) is not { } bracketed) return (null, true);
        if (name.Length == 0) return (bracketed, false);
        if (IsPlaceholder(name)) return (null, false);
        var named = Countries.Lookup(name);
        return (named is not null ? named != bracketed : strict) ? (null, true) : (bracketed, false);
    }

    [GeneratedRegex(@"^(?:國家|國籍|country|nationality)\s*:\s*", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex CountryLabel();

    [GeneratedRegex(@"\bN/A\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex NotAvailable();

    [GeneratedRegex(@"^\[([A-Za-z]{2,3})\]\s*([^,\u3001;/]*)$")]
    private static partial Regex BracketedCountry();

    public static Gender? Gender(string? raw) => (NullIfPlaceholder(raw) is { } value ? TextFolding.Nfkc(value) : null)?.ToUpperInvariant() switch
    {
        "男" or "男性" or "M" or "MALE" => SharedKernel.Gender.Male,
        "女" or "女性" or "F" or "FEMALE" => SharedKernel.Gender.Female,
        _ => null,
    };

    internal static Gender? ComparedGender(Gender? value) => value is SharedKernel.Gender.Male or SharedKernel.Gender.Female ? value : null;

    internal static bool IsAbsentValueFinding(string finding) =>
        finding is $"{Findings.Unparseable}:性別" or $"{Findings.Unparseable}:證件號碼";

    public static string? NullIfPlaceholder(string? s) =>
        string.IsNullOrWhiteSpace(s) || IsPlaceholder(s) ? null : s.Trim();

    /// <summary>Two placeholder organisations never agree.</summary>
    public static bool IsOrganization(string? s) => NullIfPlaceholder(s) is not null;

    /// <summary>Only the whole value counts: 「未提供（居住國臺灣）」, 無錫市, 無業 and 無國籍 are values.</summary>
    public static bool IsPlaceholder(string s) => Placeholders.Contains(TextFolding.Nfkc(s).Trim());

    public static bool IsDash(string s) => s.Trim() is "-" or "–" or "—" or "－";

    /// <summary>A name part beside another part, no name alone.</summary>
    public static bool IsPlaceholderNameWord(string s) =>
        TextFolding.Nfkc(s).Trim().ToUpperInvariant() is "NA" or "NULL" or "NONE";

    private static readonly HashSet<string> Placeholders = new(StringComparer.OrdinalIgnoreCase)
    {
        "-", "--", "–", "—", "未提供", "未記載", "不詳", "無", "N/A", "NA", "n.a.", "none", "null", "unknown",
        "not available", "0", "00000000", "1900-01-01", "0001-01-01", "9999-12-31",
    };
}

using System.Text.RegularExpressions;
using Aml.Core.Shared;

namespace Aml.Core.Normalization;

/// <summary>A source flag exactly as read (extraction-and-normalization.md#source-flags). NO is a value, not unknown.</summary>
public enum FlagValue { Missing, Yes, No, Unparseable }

public static partial class SourceValues
{
    /// <summary>A PEP / 黑名單 / 負面新聞 / Is RCA? cell (extraction-and-normalization.md#source-flags).</summary>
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

    /// <summary>ISO 3166-1 alpha-2 code (<see cref="Countries"/>), or null when the value does not map unambiguously (AMBIGUOUS).</summary>
    public static string? Country(string raw) => CountryValues(raw) is ([var code], false) ? code : null;

    /// <summary>
    /// The countries of a raw cell, as a text reader reads it: the whole cell first (Korea, Republic of), then its pieces
    /// split on ; / 、 ，; a piece is split on a comma only when every resulting piece is a country (Taiwan, Japan).
    /// Bare NA is a placeholder and bare NO ambiguous here; a typed record's code is <see cref="TypedCountries"/>.
    /// <paramref name="strict"/> is the reading of a country a deciding rule rests on (an identifier's jurisdiction, a
    /// nationality or citizenship; extraction-and-normalization.md#country-roles): a bracketed code with text after it
    /// ([TW] Taiwan) is that country only when the text names the same country; text that names none ([TW] Japanese registry)
    /// makes the value ambiguous instead of trusting the code.
    /// </summary>
    public static (IReadOnlyList<string> Codes, bool Ambiguous) CountryValues(string? raw, bool strict = false)
    {
        if (NullIfPlaceholder(raw) is not { } value) return ([], false);
        value = CountryLabel().Replace(TextFolding.Nfkc(value.Replace('，', ';')), "").Trim();
        // N/A is one placeholder, not two pieces split on /.
        value = NotAvailable().Replace(value, "NA");
        if (NullIfPlaceholder(value) is null) return ([], false);
        if (ReadCountry(value, strict) is (var whole, false)) return (whole is null ? [] : [whole], false);

        var codes = new List<string>();
        var ambiguous = false;
        foreach (var piece in value.Split(['、', ';', '/'], StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
            foreach (var (code, unclear) in ReadPiece(piece, strict))
            {
                if (code is not null && !codes.Contains(code)) codes.Add(code);
                ambiguous |= unclear;
            }
        return (codes, ambiguous || codes.Count == 0 && value.All(c => c is ',' or '、' or ';' or '/'));
    }

    // One piece whole; else split on commas when every part is a country or a placeholder (dropped, as beside ;) and one
    // is a country; else ambiguous.
    private static List<(string? Code, bool Ambiguous)> ReadPiece(string piece, bool strict)
    {
        var whole = ReadCountry(piece, strict);
        if (!whole.Ambiguous) return [whole];
        var parts = piece.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries).Select(p => ReadCountry(p, strict)).ToList();
        return parts.Count > 1 && parts.All(p => !p.Ambiguous) && parts.Any(p => p.Code is not null) ? parts : [whole];
    }

    /// <summary>
    /// The countries of a typed record's value (a document's issuing country, a nationality, a citizenship): an exact
    /// upper-case ISO alpha-2 code is that country (NO Norway, NA Namibia); any other value is read as a raw cell.
    /// </summary>
    internal static IReadOnlyList<string> TypedCountries(string raw) =>
        Countries.IsAlpha2(raw.Trim()) ? [raw.Trim()] : CountryValues(raw).Codes;

    /// <summary>A typed record's one country (<see cref="TypedCountries"/>), or null when it is not one country unambiguously.</summary>
    internal static string? TypedCountry(string raw) =>
        Countries.IsAlpha2(raw.Trim()) ? raw.Trim() : Country(raw);

    /// <summary>An identifier's issuing country as a typed record holds it: <see cref="TypedCountry"/>, read strictly (<see cref="CountryValues"/>).</summary>
    internal static string? IdentifierCountry(string raw) =>
        Countries.IsAlpha2(raw.Trim()) ? raw.Trim() : CountryValues(raw, strict: true) is ([var code], false) ? code : null;

    private static (string? Code, bool Ambiguous) ReadCountry(string value, bool strict = false)
    {
        if (NullIfPlaceholder(value) is null) return (null, false);
        if (BracketedCountry().Match(value) is { Success: true } m)
        {
            if (Countries.IsoCode(m.Groups[1].Value) is not { } bracketed) return (null, true);
            if (m.Groups[2].Value is { Length: > 0 } name)
            {
                if (IsPlaceholder(name)) return (null, false);
                var named = Countries.Lookup(name);
                // A different country named after the code ([TW] Japan) contradicts it; read strictly, so does text that
                // names no country.
                if (named is not null ? named != bracketed : strict) return (null, true);
            }
            return (bracketed, false);
        }
        if (value.Equals("NO", StringComparison.OrdinalIgnoreCase)) return (null, true);
        var country = Countries.Lookup(value);
        return (country, country is null);
    }

    [GeneratedRegex(@"^(?:國家|國籍|country|nationality)\s*:\s*", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex CountryLabel();

    [GeneratedRegex(@"\bN/A\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex NotAvailable();

    [GeneratedRegex(@"^\[([A-Za-z]{2,3})\]\s*([^,\u3001;/]*)$")]
    private static partial Regex BracketedCountry();

    public static Gender? Gender(string? raw) => (NullIfPlaceholder(raw) is { } value ? TextFolding.Nfkc(value) : null)?.ToUpperInvariant() switch
    {
        "男" or "男性" or "M" or "MALE" => Shared.Gender.Male,
        "女" or "女性" or "F" or "FEMALE" => Shared.Gender.Female,
        _ => null,
    };

    internal static Gender? ComparedGender(Gender? value) => value is Shared.Gender.Male or Shared.Gender.Female ? value : null;

    internal static bool IsAbsentValueFinding(string finding) =>
        finding is $"{Findings.Unparseable}:性別" or $"{Findings.Unparseable}:證件號碼";

    public static string? NullIfPlaceholder(string? s) =>
        string.IsNullOrWhiteSpace(s) || IsPlaceholder(s) ? null : s.Trim();

    /// <summary>
    /// The one validity check of an organisation (a role's, an employer's): a placeholder or blank is no organisation, so a
    /// role holding one is a role without its organisation and two of them never agree.
    /// </summary>
    public static bool IsOrganization(string? s) => NullIfPlaceholder(s) is not null;

    /// <summary>
    /// Text whose sole meaning is "no data". Only the whole value counts: 「未提供（居住國臺灣）」, 無錫市, 無業 and 無國籍 are values.
    /// </summary>
    public static bool IsPlaceholder(string s) => Placeholders.Contains(TextFolding.Nfkc(s).Trim());

    public static bool IsDash(string s) => s.Trim() is "-" or "–" or "—" or "－";

    /// <summary>A placeholder that is also a plausible name word (NA, Null, None): a name part beside another part, no name alone.</summary>
    public static bool IsPlaceholderNameWord(string s) =>
        TextFolding.Nfkc(s).Trim().ToUpperInvariant() is "NA" or "NULL" or "NONE";

    private static readonly HashSet<string> Placeholders = new(StringComparer.OrdinalIgnoreCase)
    {
        "-", "--", "–", "—", "未提供", "未記載", "不詳", "無", "N/A", "NA", "n.a.", "none", "null", "unknown",
        "not available", "0", "00000000", "1900-01-01", "0001-01-01", "9999-12-31",
    };
}

using System.Text.RegularExpressions;
using Aml.Core.SharedKernel.TextCleaning;

namespace Aml.Core.SharedKernel.Normalization;

public static partial class Countries
{
    private static readonly string[] TaiwanAliases =
    [
        "Taiwan", "台灣", "臺灣", "中華民國", "中華民國(臺灣)", "中華民國(台灣)", "ROC", "R.O.C.",
        "Republic of China", "Republic of China (Taiwan)", "Chinese Taipei",
    ];

    private static readonly Dictionary<string, string> EnglishCommonNames = new()
    {
        ["Vietnam"] = "VN",
        ["United States"] = "US",
        ["United Kingdom"] = "GB",
        ["Great Britain"] = "GB",
        ["Russia"] = "RU",
        ["South Korea"] = "KR",
        ["Republic of Korea"] = "KR",
        ["North Korea"] = "KP",
        ["Iran"] = "IR",
        ["Syria"] = "SY",
        ["Laos"] = "LA",
        ["Bolivia"] = "BO",
        ["Venezuela"] = "VE",
        ["Tanzania"] = "TZ",
        ["Moldova"] = "MD",
        ["Turkey"] = "TR",
        ["Czech Republic"] = "CZ",
        ["Macau"] = "MO",
        ["Netherlands"] = "NL",
        ["Brunei"] = "BN",
        ["Palestine"] = "PS",
        ["Micronesia"] = "FM",
        ["Ivory Coast"] = "CI",
        ["Cote d'Ivoire"] = "CI",
        ["Cape Verde"] = "CV",
        ["Swaziland"] = "SZ",
        ["Burma"] = "MM",
        ["East Timor"] = "TL",
        ["People's Republic of China"] = "CN",
        ["Hong Kong SAR"] = "HK",
        ["Macao SAR"] = "MO",
    };

    private static readonly Dictionary<string, string> ChineseCommonNames = new()
    {
        ["越南"] = "VN",
        ["中國"] = "CN",
        ["中國大陸"] = "CN",
        ["中华人民共和国"] = "CN",
        ["中華人民共和國"] = "CN",
        ["香港"] = "HK",
        ["澳門"] = "MO",
        ["日本"] = "JP",
        ["美國"] = "US",
        ["英國"] = "GB",
        ["印尼"] = "ID",
        ["印度尼西亞"] = "ID",
        ["菲律賓"] = "PH",
        ["泰國"] = "TH",
        ["馬來西亞"] = "MY",
        ["新加坡"] = "SG",
        ["緬甸"] = "MM",
        ["柬埔寨"] = "KH",
        ["南韓"] = "KR",
        ["北韓"] = "KP",
        ["大韓民國"] = "KR",
        ["加拿大"] = "CA",
        ["澳洲"] = "AU",
        ["澳大利亞"] = "AU",
        ["紐西蘭"] = "NZ",
        ["德國"] = "DE",
        ["法國"] = "FR",
        ["印度"] = "IN",
        ["俄羅斯"] = "RU",
    };

    private static readonly Dictionary<string, CountryCode> Alpha3 = CountryCode.Iso.ToDictionary(c => c.Alpha3, c => c.Country, StringComparer.OrdinalIgnoreCase);
    private static readonly Dictionary<string, CountryCode> Names = CountryCode.Iso.Select(c => (c.Name, c.Country))
        .Concat(TaiwanAliases.Select(name => (name, CountryCode.Taiwan)))
        .Concat(EnglishCommonNames.Concat(ChineseCommonNames).Select(c => (c.Key, CountryCode.Of(c.Value)!)))
        .ToDictionary(c => Key(c.Item1), c => c.Item2, StringComparer.OrdinalIgnoreCase);

    private static readonly Dictionary<string, string> DisplayNames = ChineseCommonNames.Select(c => (Code: c.Value, Name: c.Key)).Prepend((Code: CountryCode.Taiwan.Alpha2, Name: "台灣"))
        .Concat(CountryCode.Iso.Select(c => (Code: c.Country.Alpha2, c.Name))).DistinctBy(c => c.Code).ToDictionary(c => c.Code, c => c.Name, StringComparer.Ordinal);

    internal static string DisplayName(string alpha2) => DisplayNames.GetValueOrDefault(alpha2, alpha2);

    public static (IReadOnlyList<CountryCode> Codes, bool Ambiguous) CountryValues(string? raw, bool strict = false) =>
        SourceValues.NullIfPlaceholder(raw) is { } cell && SourceValues.NullIfPlaceholder(WithoutLabel(cell)) is { } value ? ReadCountries(value, strict) : ([], false);

    internal static IReadOnlyList<CountryCode> TypedCountries(string raw) =>
        CountryCode.Of(raw.Trim()) is { } typed ? [typed] : CountryValues(raw).Codes;

    internal static CountryCode? IdentifierCountry(string raw)
    {
        if (CountryCode.Of(raw.Trim()) is { } typed) return typed;
        return CountryValues(raw, strict: true) is ([var code], false) ? code : null;
    }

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

    private static (CountryCode? Code, bool Ambiguous) ReadCountry(string value, bool strict)
    {
        if (SourceValues.NullIfPlaceholder(value) is null) return (null, false);
        if (BracketedCountry().Match(value) is { Success: true } m) return ReadBracketed(m.Groups[1].Value, m.Groups[2].Value, strict);
        return !value.Equals("NO", StringComparison.OrdinalIgnoreCase) && Lookup(value) is { } country ? (country, false) : (null, true);
    }

    private static (CountryCode? Code, bool Ambiguous) ReadBracketed(string code, string name, bool strict)
    {
        if (IsoCode(code) is not { } bracketed) return (null, true);
        if (name.Length == 0) return (bracketed, false);
        if (SourceValues.IsPlaceholder(name)) return (null, false);
        var named = Lookup(name);
        var agrees = named is null ? !strict : named == bracketed;
        return agrees ? (bracketed, false) : (null, true);
    }

    private static CountryCode? Lookup(string raw)
    {
        var s = Key(raw);
        return CountryCode.Of(s) ?? Alpha3.GetValueOrDefault(s) ?? Names.GetValueOrDefault(s);
    }

    private static CountryCode? IsoCode(string code) => CountryCode.Of(code.ToUpperInvariant()) ?? Alpha3.GetValueOrDefault(code);

    private static string Key(string raw) => TextSpacing.CollapseWhiteSpace(TextFolding.Nfkc(raw));

    [GeneratedRegex(@"^(?:國家|國籍|country|nationality)\s*:\s*", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex CountryLabel();

    [GeneratedRegex(@"\bN/A\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex NotAvailable();

    [GeneratedRegex(@"^\[([A-Za-z]{2,3})\]\s*([^,、;/]*)$")]
    private static partial Regex BracketedCountry();
}

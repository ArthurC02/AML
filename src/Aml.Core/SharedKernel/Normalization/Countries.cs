using Aml.Core.SharedKernel.TextCleaning;

namespace Aml.Core.SharedKernel.Normalization;

internal static class Countries
{
    private static readonly Dictionary<string, string> TaiwanAliases = new()
    {
        ["Taiwan"] = "TW",
        ["台灣"] = "TW",
        ["臺灣"] = "TW",
        ["中華民國"] = "TW",
        ["中華民國(臺灣)"] = "TW",
        ["中華民國(台灣)"] = "TW",
        ["ROC"] = "TW",
        ["R.O.C."] = "TW",
        ["Republic of China"] = "TW",
        ["Republic of China (Taiwan)"] = "TW",
        ["Chinese Taipei"] = "TW",
    };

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

    private static readonly (string Alpha2, string Alpha3, string Name)[] Iso =
        [.. EmbeddedTables.Lines("iso-3166-1.txt").Select(line => line.Split('|')).Select(c => (c[0], c[1], c[2]))];

    private static readonly HashSet<string> Codes = Iso.Select(c => c.Alpha2).ToHashSet(StringComparer.Ordinal);
    private static readonly Dictionary<string, string> Alpha3 = Iso.ToDictionary(c => c.Alpha3, c => c.Alpha2, StringComparer.OrdinalIgnoreCase);
    private static readonly Dictionary<string, string> Names = Iso.Select(c => KeyValuePair.Create(c.Name, c.Alpha2))
        .Concat(TaiwanAliases).Concat(EnglishCommonNames).Concat(ChineseCommonNames)
        .ToDictionary(c => Key(c.Key), c => c.Value, StringComparer.OrdinalIgnoreCase);

    public static string? Lookup(string raw)
    {
        var s = Key(raw);
        return Codes.TryGetValue(s, out var code) ? code : Alpha3.TryGetValue(s, out var a) ? a : Names.GetValueOrDefault(s);
    }

    internal static string? IsoCode(string code) =>
        Codes.TryGetValue(code.ToUpperInvariant(), out var a2) ? a2 : Alpha3.GetValueOrDefault(code);

    internal static bool IsAlpha2(string value) => Codes.Contains(value);

    private static string Key(string raw) => TextSpacing.CollapseWhiteSpace(TextFolding.Nfkc(raw));
}

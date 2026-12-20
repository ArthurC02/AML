using System.Text.RegularExpressions;
using Aml.Core.PartiesAndLists;
using Aml.Core.PartiesAndLists.Parties;
using Aml.Core.SharedKernel;
using Aml.Core.SharedKernel.Dates;
using Aml.Core.SharedKernel.Normalization;
using Aml.Core.SharedKernel.Normalization.Addresses;
using Aml.Core.SharedKernel.Normalization.NameForms;
using Aml.Infra.PartiesAndLists.Txt;
using static Aml.Infra.PartiesAndLists.Txt.ExportCells;
using static Aml.Infra.PartiesAndLists.Txt.ExportValues;

namespace Aml.Infra.Cases.Txt;

/// <summary>The subject's values both subject files hold alike: name, date, address and identity document.</summary>
internal static partial class SubjectFields
{
    internal const string CountryHeadingSuffix = "(國家)";

    private const string FieldConflict = Findings.FieldConflict;

    internal static PartialDate? Date(string field, string? raw, List<string> findings)
    {
        var d = PartialDate.Parse(raw);
        if (d is null && raw is not null) findings.Add($"{Unparseable}:{field}");
        return d;
    }

    // A name is kept as written, a label before it or a second name in its cell not split off; a cell failing
    // NameComparison.IsName is dropped with an UNPARSEABLE finding.
    internal static string? Name(string field, string? value, List<string> findings)
    {
        if (value is null || NameComparison.IsName(value)) return value;
        findings.Add($"{Unparseable}:{field}");
        return null;
    }

    internal static List<string> AddressFindings(List<Address> addresses, bool duplicated, List<string> findings)
    {
        if (duplicated) findings.Add(Findings.DuplicatedAddressLine);
        findings.AddRange(addresses.Where(a => a.Conflict).Select(a => $"{FieldConflict}:{a.Role}").Distinct());
        return findings;
    }

    internal static Address MakeAddress(string role, string raw, string? countryField, List<string> findings)
    {
        if (TaiwanAddresses.IsPostalCodeOnly(raw)) return new Address(role, raw, null, null, ValueState.Ambiguous, Findings.PostalCodeOnly);
        var (normalized, finding) = TaiwanAddresses.Normalize(raw);
        var textNamesTaiwanCity = TaiwanCity().IsMatch(normalized);
        var countryFromText = textNamesTaiwanCity ? "TW" : null;
        var country = countryField is null ? countryFromText : Country($"{role}{CountryHeadingSuffix}", countryField, findings);
        var fieldContradictsText = country is not null && countryField is not null && (country == "TW" ? !raw.Any(CjkText.IsCjk) : textNamesTaiwanCity);
        return new Address(role, raw, normalized, country, ValueState.Present, finding) { Conflict = fieldContradictsText };
    }

    [GeneratedRegex("^\\d{0,6}\\s?(?:[台臺]北|新北|桃園|[台臺]中|[台臺]南|高雄|基隆|新竹|嘉義)市|^\\d{0,6}\\s?(?:新竹|苗栗|彰化|南投|雲林|嘉義|屏東|宜蘭|花蓮|[台臺]東|澎湖|金門|連江)縣")]
    private static partial Regex TaiwanCity();

    internal static List<Address> Dedupe(List<Address> addresses, out bool duplicated)
    {
        var result = addresses.DistinctBy(a => (a.Role, a.Raw)).ToList();
        duplicated = result.Count < addresses.Count;
        return result;
    }

    // The export's document labels; whether a party's label names a registration number is Core's question
    // (ScreenedSubject.IsRegistrationNumber), asked with the party type as read. The customer's document is never one here.
    internal static string? DocumentType(string? raw, string? partyType = null) => raw switch
    {
        "身分證統一編號" => "TW_NATIONAL_ID",
        "居留證" => "TW_RESIDENT_CERTIFICATE",
        "護照" => "PASSPORT",
        _ when ScreenedSubject.IsRegistrationNumber(partyType, raw) => RegistrationNumberType,
        _ => raw,
    };

    // An identifier's issuing country is read strictly (SourceValues.CountryValues).
    internal static Document? ReadDocument(string? type, string? rawNumber, string? rawCountry, string countryField, List<string> findings, string? written)
    {
        var (countries, ambiguous) = ReadCountryCell(countryField, rawCountry, findings, single: true, strict: true);
        return ExportValues.ReadDocument(type, rawNumber, !ambiguous && countries is [var code] ? code : null, ambiguous, findings, written);
    }
}

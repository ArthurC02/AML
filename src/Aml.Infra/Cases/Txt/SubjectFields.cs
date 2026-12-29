using System.Text.RegularExpressions;
using Aml.Core.PartiesAndLists;
using Aml.Core.PartiesAndLists.Parties;
using Aml.Core.SharedKernel;
using Aml.Core.SharedKernel.Dates;
using Aml.Core.SharedKernel.Normalization;
using Aml.Core.SharedKernel.Normalization.Addresses;
using Aml.Core.SharedKernel.Normalization.Identifications;
using Aml.Core.SharedKernel.Normalization.NameForms;
using Aml.Infra.PartiesAndLists.Txt;
using static Aml.Infra.PartiesAndLists.Txt.ExportCells;

namespace Aml.Infra.Cases.Txt;

internal static partial class SubjectFields
{
    internal const string CountryHeadingSuffix = "(國家)";

    internal static PartialDate? Date(ExportField field)
    {
        var d = PartialDate.Parse(field.Value);
        if (d is null && field.Value is not null) field.Find(Unparseable);
        return d;
    }

    internal static string? Name(ExportField field)
    {
        if (field.Value is not { } value || NameComparison.IsName(value)) return field.Value;
        field.Find(Unparseable);
        return null;
    }

    internal static List<Finding> AddressFindings(List<Address> addresses, bool duplicated, List<Finding> findings)
    {
        if (duplicated) findings.Add(Finding.Of(Findings.DuplicatedAddressLine));
        findings.AddRange(addresses.Where(a => a.Conflict).Select(a => Finding.Of(Findings.FieldConflict, a.Role)).Distinct());
        return findings;
    }

    internal static Address MakeAddress(string role, string raw, ExportField countryField)
    {
        if (TaiwanAddresses.IsPostalCodeOnly(raw)) return new Address(role, raw, null, null, Findings.PostalCodeOnly);
        var (normalized, finding) = TaiwanAddresses.Normalize(raw);
        var textNamesTaiwanCity = TaiwanCity().IsMatch(normalized);
        var countryFromText = textNamesTaiwanCity ? CountryCode.Taiwan : null;
        var country = countryField.Raw is null ? countryFromText : countryField.ReadCountry();
        var fieldContradictsText = country is not null && countryField.Raw is not null && (country == CountryCode.Taiwan ? !CjkText.HasCjk(raw) : textNamesTaiwanCity);
        return new Address(role, raw, normalized, country?.Alpha2, finding) { Conflict = fieldContradictsText };
    }

    [GeneratedRegex("^\\d{0,6}\\s?(?:[台臺]北|新北|桃園|[台臺]中|[台臺]南|高雄|基隆|新竹|嘉義)市|^\\d{0,6}\\s?(?:新竹|苗栗|彰化|南投|雲林|嘉義|屏東|宜蘭|花蓮|[台臺]東|澎湖|金門|連江)縣")]
    private static partial Regex TaiwanCity();

    internal static List<Address> Dedupe(List<Address> addresses, out bool duplicated)
    {
        var result = addresses.DistinctBy(a => (a.Role, a.Raw)).ToList();
        duplicated = result.Count < addresses.Count;
        return result;
    }

    internal static PartyIdentification? Identification(Func<string, ExportField> field, string? partyType = null)
    {
        var (written, issued) = (field("證件種類").Value, field("發照地").ReadIssuingCountry());
        var type = ScreenedSubject.IsRegistrationNumber(partyType, written) ? ExportField.RegistrationNumberType : IdentificationLabels.PersonType(written, issued.Code) ?? written;
        return field(FieldLabels.IdentificationNumber).ReadIdentification(type, issued, written);
    }
}

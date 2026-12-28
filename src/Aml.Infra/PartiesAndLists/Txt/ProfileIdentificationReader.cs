using Aml.Core.PartiesAndLists;
using Aml.Core.PartiesAndLists.Profiles;
using Aml.Core.SharedKernel.Normalization;
using Aml.Core.SharedKernel.Normalization.Identifications;
using static Aml.Infra.PartiesAndLists.Txt.ExportCells;

namespace Aml.Infra.PartiesAndLists.Txt;

internal static class ProfileIdentificationReader
{
    private const int IdentificationRowCells = 4;
    private const int OtherIdentifierRowCells = 3;

    internal static List<PartyIdentification> Identifications(ProfileTables tables) =>
        tables.CompleteNumberedRows("身分證明", IdentificationRowCells)
            .Select(r =>
            {
                var country = new ExportField("發照地", r[3], tables.Findings).ReadIssuingCountry();
                tables.Findings.AddRange(MissingFieldFindings([("證件號碼", true, r[2]), ("證件種類", true, r[1]), ("發照地", true, r[3])]));
                return new ExportField("證件號碼", r[2], tables.Findings).ReadIdentification(BankIdentificationTypeOfProfileId(r[1], country.Code == CountryCode.Taiwan), country, SourceValues.NullIfPlaceholder(r[1]));
            })
            .OfType<PartyIdentification>().ToList();

    private static string? BankIdentificationTypeOfProfileId(string type, bool ofTaiwan) => (SourceValues.NullIfPlaceholder(type)?.ToUpperInvariant(), ofTaiwan) switch
    {
        ("NATIONAL ID" or "NATIONAL IDENTIFICATION NUMBER", true) => "TW_NATIONAL_ID",
        ("RESIDENT CERTIFICATE", true) => "TW_RESIDENT_CERTIFICATE",
        ("PASSPORT" or "PASSPORT NO.", _) => "PASSPORT",
        var (t, _) when IdentificationNumbers.IsRegistrationLabel(t) => ExportField.RegistrationNumberType,
        ("IMO" or "IMO NUMBER" or "IMO NO.", _) => "IMO_NUMBER",
        var (other, _) => other,
    };

    internal static List<OtherIdentifier> OtherIdentifiers(ProfileTables tables) =>
        tables.CompleteNumberedRows("其他識別碼", OtherIdentifierRowCells).Select(r => new OtherIdentifier(r[1], r[2])).ToList();
}

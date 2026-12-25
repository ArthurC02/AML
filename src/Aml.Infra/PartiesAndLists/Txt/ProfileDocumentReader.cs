using Aml.Core.PartiesAndLists;
using Aml.Core.PartiesAndLists.Profiles;
using Aml.Core.SharedKernel.Normalization;
using Aml.Core.SharedKernel.Normalization.Documents;
using static Aml.Infra.PartiesAndLists.Txt.ExportCells;
using static Aml.Infra.PartiesAndLists.Txt.ExportValues;

namespace Aml.Infra.PartiesAndLists.Txt;

internal static class ProfileDocumentReader
{
    private const int DocumentRowCells = 4;
    private const int OtherIdentifierRowCells = 3;

    internal static List<Document> Documents(ProfileTables tables) =>
        tables.CompleteNumberedRows("身分證明", DocumentRowCells)
            .Select(r =>
            {
                var (countries, ambiguous) = ReadCountryCell("發照地", r[3], tables.Findings, single: true, strict: true);
                var country = !ambiguous && countries is [var code] ? code : null;
                tables.Findings.AddRange(MissingFieldFindings([("證件號碼", true, r[2]), ("證件種類", true, r[1]), ("發照地", true, r[3])]));
                return ReadDocument(BankDocumentTypeOfProfileId(r[1], country), r[2], country, ambiguous, tables.Findings, SourceValues.NullIfPlaceholder(r[1]));
            })
            .OfType<Document>().ToList();

    private static string? BankDocumentTypeOfProfileId(string type, string? country) => (SourceValues.NullIfPlaceholder(type)?.ToUpperInvariant(), country) switch
    {
        ("NATIONAL ID" or "NATIONAL IDENTIFICATION NUMBER", "TW") => "TW_NATIONAL_ID",
        ("RESIDENT CERTIFICATE", "TW") => "TW_RESIDENT_CERTIFICATE",
        ("PASSPORT" or "PASSPORT NO.", _) => "PASSPORT",
        var (t, _) when DocumentNumbers.IsRegistrationLabel(t) => RegistrationNumberType,
        ("IMO" or "IMO NUMBER" or "IMO NO.", _) => "IMO_NUMBER",
        var (other, _) => other,
    };

    internal static List<OtherIdentifier> OtherIdentifiers(ProfileTables tables) =>
        tables.CompleteNumberedRows("其他識別碼", OtherIdentifierRowCells).Select(r => new OtherIdentifier(r[1], r[2])).ToList();
}

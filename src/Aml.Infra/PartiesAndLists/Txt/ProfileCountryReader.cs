using static Aml.Infra.PartiesAndLists.Txt.ExportCells;
using static Aml.Infra.PartiesAndLists.Txt.ExportValues;

namespace Aml.Infra.PartiesAndLists.Txt;

internal static class ProfileCountryReader
{
    private const int CountryRowCells = 3;

    internal static List<string[]> Rows(ProfileTables tables) => tables.CompleteNumberedRows("國家資料", CountryRowCells);

    internal static List<string> OfKind(List<string[]> countries, string kind, List<string> findings, bool strict = false) =>
        countries.Where(r => r[1] == kind).SelectMany(r =>
        {
            findings.AddRange(MissingFieldFindings([(kind, true, r[2])]));
            return ReadCountries(kind, r[2], findings, strict);
        }).Distinct().ToList();
}

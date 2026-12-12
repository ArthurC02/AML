using static Aml.Infra.PartiesAndLists.Txt.ExportCells;
using static Aml.Infra.PartiesAndLists.Txt.ExportValues;

namespace Aml.Infra.PartiesAndLists.Txt;

/// <summary>A Profile's 國家資料 table: the countries of one kind (Citizenship, Resident of, Country of Reported Allegation).</summary>
internal static class ProfileCountryReader
{
    private const int CountryRowCells = 3;

    internal static List<string[]> Rows(ProfileTables tables) => tables.CompleteNumberedRows("國家資料", CountryRowCells);

    // Citizenship is read strictly: the name and birth match and the nationality evidence rest on it.
    internal static List<string> OfKind(List<string[]> countries, string kind, List<string> findings, bool strict = false) =>
        countries.Where(r => r[1] == kind).SelectMany(r =>
        {
            findings.AddRange(MissingFieldFindings([(kind, true, r[2])]));
            return ReadCountries(kind, r[2], findings, strict);
        }).Distinct().ToList();
}

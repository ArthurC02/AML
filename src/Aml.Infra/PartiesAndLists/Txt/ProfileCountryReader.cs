using static Aml.Infra.PartiesAndLists.Txt.ExportCells;

namespace Aml.Infra.PartiesAndLists.Txt;

internal sealed class ProfileCountryReader(ProfileTables tables)
{
    private const int CountryRowCells = 3;

    private readonly List<string[]> rows = tables.CompleteNumberedRows("國家資料", CountryRowCells);

    internal List<string> OfKind(string kind, bool strict = false) =>
        rows.Where(r => r[1] == kind).SelectMany(r =>
        {
            tables.Findings.AddRange(MissingFieldFindings([(kind, true, r[2])]));
            return new ExportField(kind, r[2], tables.Findings).ReadCountries(strict);
        }).Distinct().ToList();
}

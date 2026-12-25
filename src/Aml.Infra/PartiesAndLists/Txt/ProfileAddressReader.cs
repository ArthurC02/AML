using Aml.Core.SharedKernel.Normalization;

namespace Aml.Infra.PartiesAndLists.Txt;

internal static class ProfileAddressReader
{
    private const int AddressRowCells = 3;

    internal static List<string[]> Rows(ProfileTables tables) => tables.CompleteNumberedRows("地址", AddressRowCells);

    internal static List<string> Countries(List<string[]> addressRows, List<string> findings) =>
        addressRows.Select(r => ExportValues.Country("地址", r[^1], findings)).OfType<string>().ToList();

    internal static string Line(string[] row) => string.Join(", ", row[1..^1].Where(x => SourceValues.NullIfPlaceholder(x) is not null));
}

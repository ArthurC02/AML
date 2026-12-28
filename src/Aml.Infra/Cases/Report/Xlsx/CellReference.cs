using Aml.Core.Cases.Report;

namespace Aml.Infra.Cases.Report.Xlsx;

internal static class CellReference
{
    public static string Range(ReportTable table, string anchor = "") => $"{anchor}A{anchor}1:{anchor}{Column(table.Columns.Count - 1)}{anchor}{table.Rows.Count + 1}";

    public static string Column(int index)
    {
        var name = "";
        for (var n = index + 1; n > 0; n = (n - 1) / 26) name = (char)('A' + ((n - 1) % 26)) + name;
        return name;
    }
}

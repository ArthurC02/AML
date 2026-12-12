namespace Aml.Infra.Cases.Report.Xlsx;

internal static class CellReference
{
    public static string Range(Sheet sheet) => $"A1:{Column(Math.Max(sheet.Header.Count, 1) - 1)}{sheet.Rows.Count + 1}";

    public static string Absolute(string range) => string.Join(':', range.Split(':').Select(r => "$" + string.Concat(r.TakeWhile(char.IsLetter)) + "$" + string.Concat(r.SkipWhile(char.IsLetter))));

    public static string Column(int index)
    {
        var name = "";
        for (var n = index + 1; n > 0; n = (n - 1) / 26) name = (char)('A' + ((n - 1) % 26)) + name;
        return name;
    }
}

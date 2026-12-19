using Aml.Core.Cases.Codes;

namespace Aml.Core.Cases.Report;

/// <summary>
/// One table of a Case report: a row a value list, each cell text, a number, a time or null. Codes: the catalog entries its
/// worded cells carry (a result as 符合（HIT）), for the 代碼 table, since a worded cell is not a code.
/// </summary>
public sealed record ReportTable
{
    public ReportTable(string name, IReadOnlyList<ReportColumn> columns, IEnumerable<IReadOnlyList<object?>> rows, IEnumerable<CodeEntry?>? codes = null)
    {
        Name = name;
        Columns = columns;
        Rows = [.. rows];
        Codes = [.. (codes ?? []).OfType<CodeEntry>()];
    }

    public string Name { get; init; }

    public IReadOnlyList<ReportColumn> Columns { get; init; }

    public IReadOnlyList<IReadOnlyList<object?>> Rows { get; init; }

    public IReadOnlyList<CodeEntry> Codes { get; init; }
}

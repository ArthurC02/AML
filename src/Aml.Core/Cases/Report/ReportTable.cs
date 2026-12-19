using Aml.Core.Cases.Codes;

namespace Aml.Core.Cases.Report;

/// <summary>
/// One table of a Case report: a row a value list, each cell text, a number, a time or null. Codes: for 代碼, the entries of its
/// typed values by column header (a column left out takes its codes), as a worded or bare cell may name no single kind.
/// </summary>
public sealed record ReportTable
{
    public ReportTable(string name, IReadOnlyList<ReportColumn> columns, IEnumerable<IReadOnlyList<object?>> rows,
        IEnumerable<(string Column, CodeEntry? Entry)>? codes = null)
    {
        Name = name;
        Columns = columns;
        Rows = [.. rows];
        Codes = [.. (codes ?? []).Where(c => c.Entry is not null).Select(c => (c.Column, c.Entry!))];
        if (Codes.FirstOrDefault(c => columns.All(col => col.Header != c.Column)) is { Column: { } unknown })
            throw new ArgumentException($"Table {name} has no column {unknown} for its codes.", nameof(codes));
    }

    public string Name { get; init; }

    public IReadOnlyList<ReportColumn> Columns { get; init; }

    public IReadOnlyList<IReadOnlyList<object?>> Rows { get; init; }

    public IReadOnlyList<(string Column, CodeEntry Entry)> Codes { get; init; }
}

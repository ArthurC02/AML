using Aml.Core.Cases.Codes;

namespace Aml.Core.Cases.Report;

public sealed record TableLayout(string Name, IReadOnlyList<ReportColumn> Columns);

public sealed record ReportTable
{
    public ReportTable(TableLayout layout, IEnumerable<IReadOnlyList<object?>> rows, IEnumerable<(string Column, CodeEntry? Entry)>? codes = null)
    {
        Name = layout.Name;
        Columns = layout.Columns;
        Rows = [.. rows];
        Codes = [.. (codes ?? []).Where(c => c.Entry is not null).Select(c => (c.Column, c.Entry!))];
        if (Codes.FirstOrDefault(c => Columns.All(col => col.Header != c.Column)) is { Column: { } unknown })
            throw new ArgumentException($"Table {Name} has no column {unknown} for its codes.", nameof(codes));
    }

    public string Name { get; init; }

    public IReadOnlyList<ReportColumn> Columns { get; init; }

    public IReadOnlyList<IReadOnlyList<object?>> Rows { get; init; }

    public IReadOnlyList<(string Column, CodeEntry Entry)> Codes { get; init; }
}

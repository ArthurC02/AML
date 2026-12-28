namespace Aml.Infra.Cases.Report.Xlsx;

internal sealed record Formula(string Text, object Cached);

internal sealed record SheetCell(string Column, SheetStyle Style, object? Value = null)
{
    public static string Letter(int index) => ((char)('A' + index)).ToString();
}

internal sealed record SheetRow(int Number, IReadOnlyList<SheetCell> Cells, double? Height = null, bool Merged = false)
{
    public static SheetRow Line(int number, SheetCell cell, double? height = null) => new(number, [cell], height, Merged: true);
}

internal sealed record ColumnWidth(int First, int Last, double Width, bool Hidden = false);

internal sealed record CellRule(string Type, string Ranges, string From, string? To = null);

internal sealed record ReviewSheet(string Name, IReadOnlyList<SheetRow> Rows)
{
    private static readonly IReadOnlyList<ColumnWidth> Read = [new(1, 1, 15), new(2, 2, 36), new(3, 3, 48), new(4, 4, 43), new(5, 5, 23)];

    public static IReadOnlyList<ColumnWidth> FlowColumns { get; } = [.. Read, new(6, 6, 14), new(7, 26, 8.71)];

    public static IReadOnlyList<ColumnWidth> MarkedColumns { get; } =
        [.. Read, new(6, 7, 14, Hidden: true), new(8, 8, 15, Hidden: true), new(9, 9, 17, Hidden: true), new(10, 26, 8.71)];

    public IReadOnlyList<ColumnWidth> Columns { get; init; } = MarkedColumns;

    public IReadOnlyList<CellRule> Rules { get; init; } = [];

    public int FrozenColumns { get; init; } = 2;

    public int FrozenRows { get; init; } = 5;
}

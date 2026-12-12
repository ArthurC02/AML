using AngleSharp.Html.Dom;

namespace Aml.Infra.SharedKernel.Html;

// Spans repeat a cell's text; a few kilobytes of colspan and rowspan would otherwise spread into millions of cells.
// Both counts run across the page's tables, so many tables under the limits cannot add up past them.
internal sealed class TableGrid(VisibleText text)
{
    public const int MaxCells = 200_000, MaxCellCharacters = 20_000_000;

    private int _cells;
    private long _characters;

    public List<List<string>> Of(IHtmlTableElement table)
    {
        var grid = new List<List<string>>();
        var carried = new Dictionary<int, (string Value, int Rows)>();
        foreach (var tableRow in table.Rows.Where(r => !HiddenContent.Is(r))) grid.Add(Row(tableRow, carried));
        return grid;
    }

    private List<string> Row(IHtmlTableRowElement tableRow, Dictionary<int, (string Value, int Rows)> carried)
    {
        var row = new GridRow(this, carried);
        foreach (var cell in tableRow.Cells)
        {
            row.CarryRowSpansDown();
            row.Add(cell, text.Value(cell));
        }
        row.CarryRowSpansDown();
        return row.Cells;
    }

    private void Count(string value)
    {
        if (++_cells > MaxCells || (_characters += value.Length) > MaxCellCharacters)
            throw new FormatException($"The page's tables spread into more than {MaxCells} cells or {MaxCellCharacters} characters.");
    }

    private readonly struct GridRow(TableGrid grid, Dictionary<int, (string Value, int Rows)> carried)
    {
        public List<string> Cells { get; } = [];

        public void Add(IHtmlTableCellElement cell, string value)
        {
            for (var i = 0; i < Math.Max(1, cell.ColumnSpan); i++) AddColumn(value, cell.RowSpan);
        }

        public void CarryRowSpansDown()
        {
            while (carried.TryGetValue(Cells.Count, out var c)) CarryDown(c);
        }

        // A value spanning rows is carried into the rows below at the column it takes here.
        private void AddColumn(string value, int rowSpan)
        {
            if (rowSpan > 1) carried[Cells.Count] = (value, rowSpan - 1);
            Add(value);
        }

        private void CarryDown((string Value, int Rows) c)
        {
            if (c.Rows <= 1) carried.Remove(Cells.Count); else carried[Cells.Count] = (c.Value, c.Rows - 1);
            Add(c.Value);
        }

        private void Add(string value)
        {
            grid.Count(value);
            Cells.Add(value);
        }
    }
}

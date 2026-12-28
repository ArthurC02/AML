using Aml.Core.PublicTextReading.NewsModels.Asking.Questions;
using Aml.Core.SharedKernel.TextCleaning;
using AngleSharp.Html.Dom;

namespace Aml.Infra.PublicTextReading.Web.Html;

internal sealed class DefendantTable(List<IHtmlTableRowElement> rows, Dictionary<IHtmlTableRowElement, (int At, int Length)> ranges, string text)
{
    private readonly int[] _occupied = new int[rows[0].Cells.Length];

    public string[] Header { get; } = [.. rows[0].Cells.Select(c => TextSpacing.RemoveWhiteSpace(c.TextContent))];

    public List<DefendantRow> Confirmed { get; } = [];

    public bool Row(int i)
    {
        var cells = rows[i].Cells.ToList();
        var free = Enumerable.Range(0, Header.Length).Where(c => _occupied[c] < i).ToList();
        if (cells.Count != free.Count || cells.Count == 0 || cells.Any(c => c.ColumnSpan != 1 || c.RowSpan < 1 || c.RowSpan > rows.Count - i)) return false;
        for (var j = 0; j < cells.Count; j++) _occupied[free[j]] = i + cells[j].RowSpan - 1;
        Confirm(rows[i], cells, free);
        return true;
    }

    private void Confirm(IHtmlTableRowElement row, List<IHtmlTableCellElement> cells, List<int> free)
    {
        if (free[0] != 0 || cells[0].RowSpan != 1) return;
        if (!ranges.TryGetValue(row, out var range) || range.Length is 0 or > 200) return;
        var sentenceColumn = free.IndexOf(Array.IndexOf(Header, "宣告刑"));
        if (sentenceColumn < 0 || string.IsNullOrWhiteSpace(cells[sentenceColumn].TextContent)) return;
        var names = TextLines.Of(cells[0]).Split('\n', StringSplitOptions.RemoveEmptyEntries);
        if (names.Length > 1 && cells.Skip(1).Any(c => TextLines.Of(c).Contains('\n'))) return;
        var quote = text.Substring(range.At, range.Length);
        foreach (var name in names.Where(n => n.Length > 1 && quote.Contains(n, StringComparison.Ordinal)))
            Confirmed.Add(new DefendantRow(name, range.At, range.Length));
    }
}

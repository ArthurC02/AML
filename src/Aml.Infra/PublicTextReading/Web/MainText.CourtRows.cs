using Aml.Core.PublicTextReading;
using Aml.Core.SharedKernel;
using AngleSharp.Dom;
using AngleSharp.Html.Dom;

namespace Aml.Infra.PublicTextReading.Web;

public static partial class MainText
{
    private static List<DefendantRow>? CourtRows(Dictionary<IHtmlTableRowElement, (int At, int Length)> ranges, string text)
    {
        List<DefendantRow> result = [];
        foreach (var table in ranges.Keys.Select(r => r.Closest("table")).OfType<IHtmlTableElement>().Distinct())
            result.AddRange(Defendants(table, ranges, text));
        return result.Count == 0 ? null : result;
    }

    // A ruling's table of defendants: 被告 first among 3 to 16 distinct header cells holding 宣告罪名 and 宣告刑, none of them
    // spanning, no table inside. A row whose first cell is its own and whose sentence is written gives each name of that cell
    // its quote, the row's place in the text; a row whose name cell is merged is skipped. None when the table is not one,
    // or a cell spans columns or past the table, or a row's cells do not fill its free columns (no single physical owner
    // and outcome column).
    private static List<DefendantRow> Defendants(IHtmlTableElement table, Dictionary<IHtmlTableRowElement, (int At, int Length)> ranges, string text)
    {
        var rows = table.Rows.ToList();
        if (rows.Count < 2) return [];
        var header = rows[0].Cells.Select(c => TextSpacing.RemoveWhiteSpace(c.TextContent)).ToArray();
        if (header.Length is < 3 or > 16 || header[0] != "被告" || !header.Contains("宣告罪名") || !header.Contains("宣告刑")
            || header.Distinct().Count() != header.Length || rows[0].Cells.Any(c => c.ColumnSpan != 1 || c.RowSpan != 1)
            || table.QuerySelector("table") is not null) return [];

        int[] occupied = new int[header.Length];
        List<DefendantRow> confirmed = [];
        for (var i = 1; i < rows.Count; i++)
        {
            var cells = rows[i].Cells.ToList();
            var free = Enumerable.Range(0, header.Length).Where(c => occupied[c] < i).ToList();
            if (cells.Count != free.Count || cells.Count == 0 || cells.Any(c => c.ColumnSpan != 1 || c.RowSpan < 1 || c.RowSpan > rows.Count - i)) return [];
            for (var j = 0; j < cells.Count; j++) occupied[free[j]] = i + cells[j].RowSpan - 1;
            if (free[0] != 0 || cells[0].RowSpan != 1) continue;
            if (!ranges.TryGetValue(rows[i], out var range) || range.Length is 0 or > 200) continue;
            var sentenceColumn = free.IndexOf(Array.IndexOf(header, "宣告刑"));
            if (sentenceColumn < 0 || string.IsNullOrWhiteSpace(cells[sentenceColumn].TextContent)) continue;
            var names = Lines(cells[0]).Split('\n', StringSplitOptions.RemoveEmptyEntries);
            if (names.Length > 1 && cells.Skip(1).Any(c => Lines(c).Contains('\n'))) continue;
            var quote = text.Substring(range.At, range.Length);
            foreach (var name in names.Where(n => n.Length > 1 && quote.Contains(n, StringComparison.Ordinal)))
                confirmed.Add(new DefendantRow(name, range.At, range.Length));
        }
        return confirmed;
    }
}

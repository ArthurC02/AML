using Aml.Core.PublicTextReading.NewsModels.Asking.Questions;
using AngleSharp.Dom;
using AngleSharp.Html.Dom;

namespace Aml.Infra.PublicTextReading.Web.Html;

internal static class CourtTables
{
    public static List<DefendantRow>? Rows(Dictionary<IHtmlTableRowElement, (int At, int Length)> ranges, string text)
    {
        List<DefendantRow> result = [];
        foreach (var table in ranges.Keys.Select(r => r.Closest("table")).OfType<IHtmlTableElement>().Distinct())
            result.AddRange(Defendants(table, ranges, text));
        return result.Count == 0 ? null : result;
    }

    private static List<DefendantRow> Defendants(IHtmlTableElement table, Dictionary<IHtmlTableRowElement, (int At, int Length)> ranges, string text)
    {
        var rows = table.Rows.ToList();
        if (rows.Count < 2) return [];
        var read = new DefendantTable(rows, ranges, text);
        if (!IsDefendantHeader(read.Header, rows[0], table)) return [];
        var columns = Enumerable.Range(1, rows.Count - 1).Select(read.FreeColumns).TakeWhile(free => free is not null).ToList();
        return columns.Count == rows.Count - 1 ? [.. columns.SelectMany((free, i) => read.Defendants(rows[i + 1], free!))] : [];
    }

    private static bool IsDefendantHeader(string[] header, IHtmlTableRowElement first, IHtmlTableElement table) =>
        header.Length is >= 3 and <= 16 && header[0] == "被告" && header.Contains("宣告罪名") && header.Contains("宣告刑")
        && header.Distinct().Count() == header.Length && first.Cells.All(c => c.ColumnSpan == 1 && c.RowSpan == 1)
        && table.QuerySelector("table") is null;
}

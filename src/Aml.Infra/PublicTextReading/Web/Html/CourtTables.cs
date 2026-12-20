using Aml.Core.PublicTextReading.NewsModels.Asking.Questions;
using Aml.Core.SharedKernel.TextCleaning;
using AngleSharp.Dom;
using AngleSharp.Html.Dom;

namespace Aml.Infra.PublicTextReading.Web.Html;

/// <summary>A court table's rows as the text holds them (external-sources.md#main-text-of-a-web-page).</summary>
internal static class CourtTables
{
    public static List<DefendantRow>? Rows(Dictionary<IHtmlTableRowElement, (int At, int Length)> ranges, string text)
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
        if (!IsDefendantHeader(header, rows[0], table)) return [];
        var read = new DefendantTable(rows, header, ranges, text);
        var fits = true;
        for (var i = 1; fits && i < rows.Count; i++) fits = read.Row(i);
        return fits ? read.Confirmed : [];
    }

    private static bool IsDefendantHeader(string[] header, IHtmlTableRowElement first, IHtmlTableElement table) =>
        header.Length is >= 3 and <= 16 && header[0] == "被告" && header.Contains("宣告罪名") && header.Contains("宣告刑")
        && header.Distinct().Count() == header.Length && first.Cells.All(c => c.ColumnSpan == 1 && c.RowSpan == 1)
        && table.QuerySelector("table") is null;
}

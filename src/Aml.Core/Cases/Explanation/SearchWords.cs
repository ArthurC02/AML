using System.Globalization;

namespace Aml.Core.Cases.Explanation;

public static class SearchWords
{
    public static string? Said(LatestSearch? search) => search is { DocumentsNotRead: > 0 }
        ? NotCheckedWords.Said("網頁搜尋", "相關網頁", [$"保留的網頁中有 {search.DocumentsNotRead.ToString(CultureInfo.InvariantCulture)} 頁未讀取"]) : null;
}

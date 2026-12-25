using System.Globalization;

namespace Aml.Core.Cases.Explanation;

public static class SearchWords
{
    /// <summary>What the latest search did not read, for the conclusion, the explanation and the report alike; null when it read everything.</summary>
    public static string? Said(LatestSearch? search) => search is { PagesNotRead: > 0 }
        ? NotCheckedWords.Said("網頁搜尋", "相關網頁", [$"保留的網頁中有 {search.PagesNotRead.ToString(CultureInfo.InvariantCulture)} 頁未讀取"]) : null;
}

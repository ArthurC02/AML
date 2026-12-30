using System.Globalization;
using Aml.Core.Cases.Codes;
using Aml.Core.Cases.JudgmentLookups;
using Aml.Core.PublicTextReading.Digest;
using Aml.Core.PublicTextReading.Lookups;
using Aml.Core.SharedKernel;

namespace Aml.Core.Cases.Explanation;

public static class NotCheckedWords
{
    public static string? Said(UnreadNews? news) => news is { } unread ? $"有新聞{NewsSummaryWords.NotRead(unread)}，不得視為沒有負面事件" : null;

    public static string? Said(LatestSearch? search)
    {
        if (search is null || search.NotChecked().Count == 0) return null;
        var notAsked = (search.NotAsked ?? []).Select(CodeCatalog.Table.Name);
        return $"網頁搜尋不完整，不得視為查無相關網頁（{Phrasing.Join(search.DocumentsNotRead > 0 ? notAsked.Append($"保留的網頁中有 {N(search.DocumentsNotRead)} 頁未讀取") : notAsked)}）";
    }

    public static string? Said(JudgmentLookup? lookup)
    {
        if (lookup is null) return null;
        return (lookup.Complete ? "裁判書查詢完整" : $"裁判書查詢不完整，不得視為查無裁判書（{Phrasing.Join(lookup.Incomplete.Select(Cause))}）")
            + Namesakes(lookup)
            + (lookup.Coverage?.Judgments is { } covered ? Covered(covered) : "");
    }

    private static string Namesakes(JudgmentLookup lookup)
    {
        const string farOff = "因所載年齡或出生日期相差三年以上而未比對";
        if (lookup is { LeftOut: > 0, Judgments.Count: 0 }) return $"；查到的 {N(lookup.LeftOut)} 位同名者都{farOff}";
        return Compared(lookup) + (lookup.LeftOut > 0 ? $"；另有 {N(lookup.LeftOut)} 位同名者{farOff}" : "");
    }

    private static string Compared(JudgmentLookup lookup)
    {
        var compared = lookup.Judgments.Count(j => j.Pinned);
        if (compared > 0) return $"；已比對 {N(compared)} 份載有同名者的裁判書";
        return lookup.Complete ? "；沒有載有同名者的裁判書" : "";
    }

    private static string Covered(JudgmentCoverage c) =>
        $"；只含 {Day(c.From)} 至 {Day(c.Through)} 已收集的{Phrasing.Join(c.Kinds.Select(Kind))}裁判書"
        + (c.Courts.Count > 0 ? $"，法院限 {Phrasing.Join(c.Courts)}" : "")
        + (c.NotRead > 0 ? $"（該期間收集的全部裁判書中有 {N(c.NotRead)} 份未能讀取，不知是否載有同名者）" : "");

    private static string Kind(string letter) => letter switch
    {
        "V" => "民事",
        "M" => "刑事",
        "A" => "行政",
        "P" => "懲戒",
        "C" => "憲法",
        _ => letter,
    };

    private static string Cause(string code) => (CodeCatalog.Table.Find("JUDGMENT_LOOKUP_GAP", code) ?? CodeCatalog.Table.Find("LOOKUP_INCOMPLETE", code))?.Name ?? code;

    private static string Day(DateOnly day) => day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    private static string N(int count) => count.ToString(CultureInfo.InvariantCulture);
}

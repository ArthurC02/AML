using System.Globalization;
using Aml.Core.Cases.Codes;
using Aml.Core.Cases.JudgmentLookups;
using Aml.Core.PublicTextReading.Lookups;

namespace Aml.Core.Cases.Explanation;

public static class JudgmentLookupWords
{
    /// <summary>What the lookup did and did not check, for the conclusion, the explanation and the report alike.</summary>
    public static string? Said(JudgmentLookup? lookup) => lookup is null ? null
        : (lookup.Complete ? "裁判書查詢完整" : NotCheckedWords.Said("裁判書查詢", "裁判書", lookup.Incomplete.Select(Cause)))
        + Namesakes(lookup)
        + (lookup.Coverage?.Judgments is { } covered ? Covered(covered) : "");

    private static string Namesakes(JudgmentLookup lookup)
    {
        const string farOff = "因所載年齡或出生日期相差三年以上而未比對";
        var compared = lookup.Judgments.Count(j => j.Pinned);
        if (lookup is { LeftOut: > 0, Judgments.Count: 0 }) return $"；查到的 {N(lookup.LeftOut)} 位同名者都{farOff}";
        return (compared > 0 ? $"；已比對 {N(compared)} 份載有同名者的裁判書" : lookup.Complete ? "；沒有載有同名者的裁判書" : "")
            + (lookup.LeftOut > 0 ? $"；另有 {N(lookup.LeftOut)} 位同名者{farOff}" : "");
    }

    private static string Covered(JudgmentCoverage c) =>
        $"；只含 {Day(c.From)} 至 {Day(c.Through)} 已收集的{string.Join("、", c.Kinds.Select(Kind))}裁判書"
        + (c.Courts.Count > 0 ? $"，法院限 {string.Join("、", c.Courts)}" : "")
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

    private static string Cause(string code) => (CodeCatalog.Find("JUDGMENT_LOOKUP_GAP", code) ?? CodeCatalog.Find("LOOKUP_INCOMPLETE", code))?.Name ?? code;

    private static string Day(DateOnly day) => day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    private static string N(int count) => count.ToString(CultureInfo.InvariantCulture);
}

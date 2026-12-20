using System.Globalization;
using Aml.Core.Cases.Assessment;
using Aml.Core.Cases.Scoring;
using Aml.Core.Cases.State;
using Aml.Core.SharedKernel;
using static Aml.Core.SharedKernel.EnumCodes;

namespace Aml.Core.Cases.Report;

public sealed partial record CaseReport
{
    private static ReportTable About(CaseRecord c, AnalysisRecord r, bool withIdentifierValues, IEnumerable<ReportTable> tables)
    {
        var rows = CaseItems(c, r, withIdentifierValues);
        if (r.Lineage is { } l) rows.AddRange(LineageItems(l));
        if (r.Quality is { } q) rows.AddRange(QualityItems(q));
        // The evidence score table's own note, where a reader of that table looks for what it means.
        rows.Add(Item("表", "證據分數", ScoringRule.Note));
        rows.AddRange(tables.SelectMany(t => t.Columns.Select(col => Item("欄位", $"{t.Name}．{col.Header}", $"{col.Field}：{col.Meaning}"))));
        return new("說明", [new("類別", "", ""), new("項目", "", ""), new("值", "", "")], rows);
    }

    private static IReadOnlyList<object?> Item(string group, string name, object? value) => [group, name, value];

    private static List<IReadOnlyList<object?>> CaseItems(CaseRecord c, AnalysisRecord r, bool withIdentifierValues) =>
        [
            Item("案件", "案件編號", c.CaseId.ToString()),
            Item("案件", "受檢對象參考碼", c.SubjectRef),
            Item("案件", "觸發事件編號", c.TriggerEventId.ToString()),
            Item("案件", "案件狀態", Code(c.Status)),
            Item("案件", "revision", r.Revision),
            Item("案件", "生效 revision", c.EffectiveRevision),
            Item("案件", "分析時間（UTC）", r.CreatedAt),
            Item("案件", "結果", ResultLabels.Of(r.CaseResult)),
            Item("案件", "結果代碼", Code(r.CaseResult)),
            // The case conclusion speaks of the effective revision; another revision only says which one is effective.
            Item("案件", "結論", r.Revision == c.EffectiveRevision ? CaseViews.Summary(c, r).Conclusion
                : $"此 revision 不是生效 revision；{(c.EffectiveRevision is { } e ? $"生效 revision 為 {e}" : "尚無生效 revision")}"),
            Item("案件", "無法評估的名單", Joined(r.Result.NotEvaluatedProfiles.Select(k => k.ToString()))),
            Item("案件", "內容", withIdentifierValues
                ? "完整：含識別值與比對值，依個人資料規定保管"
                : "摘要：不含識別值與比對值，個人資料只含姓名"),
            Item("案件", "與前一生效 revision 的變更", r.Explanation?.ChangesFromPreviousRevision is { } changes ? $"{changes.Count} 項，見「變更」" : "第一次分析，無前一個生效 revision"),
        ];

    private static IEnumerable<IReadOnlyList<object?>> LineageItems(AnalysisLineage l)
    {
        foreach (var f in l.InputFiles) yield return Item("沿革", $"輸入檔 {f.Name}", f.Sha256);
        foreach (var p in l.Profiles)
            yield return Item("沿革", $"名單 {p.ProfileId}", $"{p.Origin}{(p.ListVersion is { } v ? $" 第 {v} 版" : "")}{(p.ContentHash is { } h ? $"，內容雜湊 {h}" : "")}");
        yield return Item("沿革", "名單條件規則版本", l.SourcePolicyVersion);
        yield return Item("沿革", "代碼字典版本", l.CodeCatalogVersion);
        yield return Item("沿革", "儲存格式版本", l.SchemaVersion);
        yield return Item("沿革", "應用程式版本", l.AppVersion);
        yield return Item("沿革", "分析基準日", l.AsOf.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
        if (l.NewsModelVersion is { } model) yield return Item("沿革", "新聞模型版本", model);
        if (l.ScorePolicyVersion is { } score) yield return Item("沿革", "評分規則版本（證據分數，提案未核准）", score);
        // Named by its statistics file, not by the country code: a country code is also a customer's value, kept out of the default view.
        foreach (var n in l.NameFrequency ?? [])
            yield return Item("沿革", $"姓名統計 {n.Source}", string.Create(CultureInfo.InvariantCulture, $"倍數 {n.DependenceFactor}，同名同姓上限 {n.MaxNamesakes}"));
    }

    private static IEnumerable<IReadOnlyList<object?>> QualityItems(AnalysisQuality q) =>
    [
        Item("品質", "hit 數", q.Hits),
        Item("品質", "比對格數", q.ComparisonCells),
        Item("品質", $"{NoData}格數", q.MissingCells),
        Item("品質", $"{CatalogName(ComparisonStatus.Uncertain)}格數", q.UncertainCells),
        Item("品質", $"{CatalogName(ComparisonStatus.Conflict)}格數", q.ConflictCells),
        Item("品質", $"{NoData}率", q.MissingRate),
        Item("品質", $"{CatalogName(ComparisonStatus.Uncertain)}率", q.UncertainRate),
        Item("品質", $"{CatalogName(ComparisonStatus.Conflict)}率", q.ConflictRate),
        Item("品質", "無法評估的名單數", q.NotEvaluatedProfiles),
        .. q.FindingCounts.OrderBy(f => f.Key, StringComparer.Ordinal).Select(f => Item("品質", $"finding {f.Key}", f.Value)),
    ];
}

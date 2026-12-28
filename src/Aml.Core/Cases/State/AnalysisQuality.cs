using System.ComponentModel;
using Aml.Core.Cases.Codes;
using Aml.Core.Cases.Explanation;
using Aml.Core.SharedKernel;

namespace Aml.Core.Cases.State;

public sealed record AnalysisQuality(
    [property: Description("警示數")] int Alerts,
    [property: Description("比對格數（每個警示 9 格）")] int ComparisonCells,
    [property: Description("無資料（SUBJECT_MISSING、PROFILE_MISSING）的格數")] int MissingCells,
    [property: Description("無法判定（UNCERTAIN）的格數")] int UncertainCells,
    [property: Description("不一致（CONFLICT）的格數")] int ConflictCells,
    [property: Description("無資料率；沒有比對格時為 null")] double? MissingRate,
    [property: Description("無法判定率；沒有比對格時為 null")] double? UncertainRate,
    [property: Description("不一致率；沒有比對格時為 null")] double? ConflictRate,
    [property: Description("無法評估的名單數")] int NotEvaluatedProfiles,
    [property: Description("資料品質 finding 依代碼計數（每個警示計一次）")] IReadOnlyDictionary<string, int> FindingCounts)
{
    public static AnalysisQuality Of(IReadOnlyList<AlertExplanation> alerts, IEnumerable<Finding> subjectFindings, int notEvaluated)
    {
        var cells = alerts.SelectMany(h => h.Comparison).ToList();
        int Count(params ComparisonStatus[] s) => cells.Count(c => s.Contains(c.Status));
        var missing = Count(ComparisonStatus.SubjectMissing, ComparisonStatus.ProfileMissing);
        var uncertain = Count(ComparisonStatus.Uncertain);
        var conflict = Count(ComparisonStatus.Conflict);
        var findings = CountAlertsPerFindingKey(FindingsPerAlert(alerts, subjectFindings));
        return new AnalysisQuality(alerts.Count, cells.Count, missing, uncertain, conflict, null, null, null, notEvaluated, findings).WithRates();
    }

    public AnalysisQuality WithRates() => this with { MissingRate = Rate(MissingCells), UncertainRate = Rate(UncertainCells), ConflictRate = Rate(ConflictCells) };

    private double? Rate(int cells) => ComparisonCells == 0 ? null : (double)cells / ComparisonCells;

    private static IEnumerable<IReadOnlyList<string>> FindingsPerAlert(IReadOnlyList<AlertExplanation> alerts, IEnumerable<Finding> subjectFindings) =>
        alerts.Count == 0 ? [subjectFindings.Select(f => f.ToString()).ToList()] : alerts.Select(h => h.DataQualityFindings);

    private static Dictionary<string, int> CountAlertsPerFindingKey(IEnumerable<IReadOnlyList<string>> findingsPerAlert) =>
        findingsPerAlert
            .SelectMany(findings => findings.Select(CodeCatalog.Key).Distinct())
            .GroupBy(k => k, StringComparer.Ordinal).OrderBy(g => g.Key, StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.Count(), StringComparer.Ordinal);
}

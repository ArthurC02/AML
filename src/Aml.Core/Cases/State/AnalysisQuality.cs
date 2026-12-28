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
    [property: Description("無法評估的名單數")] int NotEvaluatedProfiles,
    [property: Description("資料品質 finding 依代碼計數（每個警示計一次）")] IReadOnlyDictionary<string, int> FindingCounts)
{
    [Description("無資料率；沒有比對格時為 null")]
    public double? MissingRate => Rate(MissingCells);

    [Description("無法判定率；沒有比對格時為 null")]
    public double? UncertainRate => Rate(UncertainCells);

    [Description("不一致率；沒有比對格時為 null")]
    public double? ConflictRate => Rate(ConflictCells);

    public static AnalysisQuality Of(IReadOnlyList<AlertExplanation> alerts, IEnumerable<Finding> subjectFindings, int notEvaluated)
    {
        var cells = alerts.SelectMany(alert => alert.Comparison).ToList();
        int Count(params ComparisonStatus[] s) => cells.Count(c => s.Contains(c.Status));
        var missing = Count(ComparisonStatus.SubjectMissing, ComparisonStatus.ProfileMissing);
        var uncertain = Count(ComparisonStatus.Uncertain);
        var conflict = Count(ComparisonStatus.Conflict);
        var findings = CountAlertsPerFindingKey(FindingsPerAlert(alerts, subjectFindings));
        return new AnalysisQuality(alerts.Count, cells.Count, missing, uncertain, conflict, notEvaluated, findings);
    }

    private double? Rate(int cells) => ComparisonCells == 0 ? null : (double)cells / ComparisonCells;

    private static IEnumerable<IReadOnlyList<string>> FindingsPerAlert(IReadOnlyList<AlertExplanation> alerts, IEnumerable<Finding> subjectFindings) =>
        alerts.Count == 0 ? [subjectFindings.Select(f => f.ToString()).ToList()] : alerts.Select(alert => alert.DataQualityFindings);

    private static Dictionary<string, int> CountAlertsPerFindingKey(IEnumerable<IReadOnlyList<string>> findingsPerAlert) =>
        findingsPerAlert
            .SelectMany(findings => findings.Select(CodeCatalog.Key).Distinct())
            .GroupBy(k => k, StringComparer.Ordinal).OrderBy(g => g.Key, StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.Count(), StringComparer.Ordinal);
}

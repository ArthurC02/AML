using System.ComponentModel;
using Aml.Core.Cases.Codes;
using Aml.Core.Cases.Explanation;
using Aml.Core.SharedKernel;

namespace Aml.Core.Cases.State;

public sealed record AnalysisQuality(
    [property: Description("hit 數")] int Hits,
    [property: Description("比對格數（每個 hit 9 格）")] int ComparisonCells,
    [property: Description("無資料（SUBJECT_MISSING、PROFILE_MISSING）的格數")] int MissingCells,
    [property: Description("無法判定（UNCERTAIN）的格數")] int UncertainCells,
    [property: Description("不一致（CONFLICT）的格數")] int ConflictCells,
    [property: Description("無資料率；沒有比對格時為 null")] double? MissingRate,
    [property: Description("無法判定率；沒有比對格時為 null")] double? UncertainRate,
    [property: Description("不一致率；沒有比對格時為 null")] double? ConflictRate,
    [property: Description("無法評估的名單數")] int NotEvaluatedProfiles,
    [property: Description("資料品質 finding 依代碼計數（每個 hit 計一次）")] IReadOnlyDictionary<string, int> FindingCounts)
{
    public static AnalysisQuality Of(IReadOnlyList<HitExplanation> hits, IEnumerable<string> subjectFindings, int notEvaluated)
    {
        var cells = hits.SelectMany(h => h.Comparison).ToList();
        int Count(params ComparisonStatus[] s) => cells.Count(c => s.Contains(c.Status));
        var missing = Count(ComparisonStatus.SubjectMissing, ComparisonStatus.ProfileMissing);
        var uncertain = Count(ComparisonStatus.Uncertain);
        var conflict = Count(ComparisonStatus.Conflict);
        var findings = CountHitsPerFindingKey(FindingsPerHit(hits, subjectFindings));
        return FromCounts(hits.Count, cells.Count, missing, uncertain, conflict, notEvaluated, findings);
    }

    public static AnalysisQuality FromCounts(int hits, int comparisonCells, int missingCells, int uncertainCells, int conflictCells,
        int notEvaluatedProfiles, IReadOnlyDictionary<string, int> findingCounts)
    {
        double? Rate(int cells) => comparisonCells == 0 ? null : (double)cells / comparisonCells;
        return new(hits, comparisonCells, missingCells, uncertainCells, conflictCells,
            Rate(missingCells), Rate(uncertainCells), Rate(conflictCells), notEvaluatedProfiles, findingCounts);
    }

    private static IEnumerable<IReadOnlyList<string>> FindingsPerHit(IReadOnlyList<HitExplanation> hits, IEnumerable<string> subjectFindings) =>
        hits.Count == 0 ? [subjectFindings.ToList()] : hits.Select(h => h.DataQualityFindings);

    private static Dictionary<string, int> CountHitsPerFindingKey(IEnumerable<IReadOnlyList<string>> findingsPerHit) =>
        findingsPerHit
            .SelectMany(findings => findings.Select(CodeCatalog.Key).Distinct())
            .GroupBy(k => k, StringComparer.Ordinal).OrderBy(g => g.Key, StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.Count(), StringComparer.Ordinal);
}

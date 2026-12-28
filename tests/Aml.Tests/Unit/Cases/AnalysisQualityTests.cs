using Aml.Core.Cases.State;
using Aml.Core.SharedKernel;

namespace Aml.Tests.Unit.Cases;

[Unit(typeof(AnalysisQuality))]
public class AnalysisQualityTests
{
    [Fact]
    public void Rates_keep_the_counts_and_divide_each_cell_count_by_the_total_cells()
    {
        var q = new AnalysisQuality(2, 18, 3, 1, 0, 1, new Dictionary<string, int>());

        Assert.Equal((2, 18, 3, 1, 0, 1), (q.Alerts, q.ComparisonCells, q.MissingCells, q.UncertainCells, q.ConflictCells, q.NotEvaluatedProfiles));
        Assert.Equal<(double?, double?, double?)>((3d / 18, 1d / 18, 0), (q.MissingRate, q.UncertainRate, q.ConflictRate));
        Assert.Empty(q.FindingCounts);
    }

    [Fact]
    public void No_alerts_gives_null_rates_and_counts_subject_findings_by_key()
    {
        var q = AnalysisQuality.Of([], Found.Of("ENCODING_FALLBACK:a.txt", "ENCODING_FALLBACK:a.txt", "PLACEHOLDER_DASH"), notEvaluated: 2);

        Assert.Equal(0, q.Alerts);
        Assert.Equal(0, q.ComparisonCells);
        Assert.Null(q.MissingRate);
        Assert.Null(q.UncertainRate);
        Assert.Null(q.ConflictRate);
        Assert.Equal(2, q.NotEvaluatedProfiles);
        Assert.Equal(new Dictionary<string, int> { ["ENCODING_FALLBACK"] = 1, ["PLACEHOLDER_DASH"] = 1 }, q.FindingCounts);
    }

    [Fact]
    public void Cells_are_counted_by_status_and_each_finding_key_once_per_alert()
    {
        var pair = ReportedCase.PairRevision().Explanation!.Alerts[0];
        ComparisonStatus[] cells = [ComparisonStatus.SubjectMissing, ComparisonStatus.ProfileMissing, ComparisonStatus.ProfileMissing, ComparisonStatus.Uncertain,
            ComparisonStatus.Uncertain, ComparisonStatus.Conflict, ComparisonStatus.Exact, ComparisonStatus.Partial];
        var alert = pair with
        {
            Comparison = [.. cells.Select(status => pair.Comparison[0] with { Status = status })],
            DataQualityFindings = ["ENCODING_FALLBACK:a.txt", "ENCODING_FALLBACK:b.txt", "PLACEHOLDER_DASH"],
        };

        var q = AnalysisQuality.Of([alert, alert], Found.Of("SUBJECT_ONLY"), notEvaluated: 0);

        Assert.Equal((2, 16, 6, 4, 2), (q.Alerts, q.ComparisonCells, q.MissingCells, q.UncertainCells, q.ConflictCells));
        Assert.Equal(new Dictionary<string, int> { ["ENCODING_FALLBACK"] = 2, ["PLACEHOLDER_DASH"] = 2 }, q.FindingCounts);
    }
}

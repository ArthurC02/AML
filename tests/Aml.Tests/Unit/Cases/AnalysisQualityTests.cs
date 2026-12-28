using Aml.Core.Cases.State;

namespace Aml.Tests.Unit.Cases;

[Unit(typeof(AnalysisQuality))]
public class AnalysisQualityTests
{
    [Fact]
    public void Rates_keep_the_counts_and_divide_each_cell_count_by_the_total_cells()
    {
        var q = new AnalysisQuality(2, 18, 3, 1, 0, null, null, null, 1, new Dictionary<string, int>()).WithRates();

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

}

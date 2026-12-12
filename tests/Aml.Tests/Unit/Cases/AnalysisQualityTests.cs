using Aml.Core.Cases.State;

namespace Aml.Tests.Unit.Cases;

/// <summary>
/// Analysis quality from counts: each cell count divided by the total cells, no rates without comparison cells or hits,
/// and the subject's findings counted once each, by catalog key.
/// </summary>
[Unit(typeof(AnalysisQuality))]
public class AnalysisQualityTests
{
    [Fact]
    public void FromCounts_keeps_counts_and_divides_each_cell_count_by_the_total_cells()
    {
        var q = AnalysisQuality.FromCounts(2, 18, 3, 1, 0, 1, new Dictionary<string, int>());

        Assert.Equal((2, 18, 3, 1, 0, 1), (q.Hits, q.ComparisonCells, q.MissingCells, q.UncertainCells, q.ConflictCells, q.NotEvaluatedProfiles));
        Assert.Equal<(double?, double?, double?)>((3d / 18, 1d / 18, 0), (q.MissingRate, q.UncertainRate, q.ConflictRate));
        Assert.Empty(q.FindingCounts);
    }

    [Fact]
    public void FromCounts_without_comparison_cells_has_no_rates()
    {
        var q = AnalysisQuality.FromCounts(0, 0, 0, 0, 0, 2, new Dictionary<string, int>());

        Assert.Equal<(double?, double?, double?)>((null, null, null), (q.MissingRate, q.UncertainRate, q.ConflictRate));
        Assert.Equal(2, q.NotEvaluatedProfiles);
    }

    [Fact]
    public void No_hits_gives_null_rates_and_counts_subject_findings_by_key()
    {
        var q = AnalysisQuality.Of([], ["ENCODING_FALLBACK:a.txt", "ENCODING_FALLBACK:a.txt", "PLACEHOLDER_DASH"], notEvaluated: 2);

        Assert.Equal(0, q.Hits);
        Assert.Equal(0, q.ComparisonCells);
        Assert.Null(q.MissingRate);
        Assert.Null(q.UncertainRate);
        Assert.Null(q.ConflictRate);
        Assert.Equal(2, q.NotEvaluatedProfiles);
        Assert.Equal(new Dictionary<string, int> { ["ENCODING_FALLBACK"] = 1, ["PLACEHOLDER_DASH"] = 1 }, q.FindingCounts);
    }

}

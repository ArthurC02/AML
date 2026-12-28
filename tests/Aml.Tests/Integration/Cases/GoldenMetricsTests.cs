using Aml.Core.Cases;
using Aml.Core.Cases.Assessment;
using Aml.Core.Cases.Explanation;
using Aml.Core.Cases.Scoring;
using Aml.Core.Cases.State;
using Aml.Core.IdentityAdjudication;
using Aml.Infra.Cases.Txt;

namespace Aml.Tests.Integration.Cases;

[Integration(typeof(CaseAnalyzer))]
public class GoldenMetricsTests
{
    private static readonly Dictionary<string, bool?> SamePerson = new()
    {
        ["GC-01"] = false,
        ["GC-02"] = false,
        ["GC-03"] = true,
        ["GC-11"] = true,
        ["GC-12"] = null,
    };

    private sealed record Pair(string Gc, AlertResult Alert, AlertExplanation Explanation, bool? Truth);

    private sealed record Measured(List<Pair> Pairs, int Rows, int StableCases)
    {
        public List<Pair> AutoNoMatch => [.. Pairs.Where(p => p.Alert.PairResult == ScreeningAssessment.NoHit)];

        public List<Pair> Probable => [.. Pairs.Where(p => p.Alert.Identity.Decision == IdentityDecision.ProbableMatch && p.Truth is not null)];
    }

    private static Measured Measure()
    {
        var pairs = new List<Pair>();
        int rows = 0, stableCases = 0;
        foreach (var (gc, truth) in SamePerson)
        {
            var input = TxtCaseReader.Read(GoldenCaseFiles.Folder(gc));
            var a = CaseAnalyzer.Analyze(input, TestDates.AsOf);
            var e = ExplanationBuilder.Build(input, a);
            rows += input.Rows.Count;
            pairs.AddRange(a.Alerts.Zip(e.Alerts, (h, x) => new Pair(gc, h, x, truth)));
            if (RevisionChanges.Compare(RevisionChanges.Snapshot(a), RevisionChanges.Snapshot(CaseAnalyzer.Analyze(input, TestDates.AsOf)), []).Count == 0) stableCases++;
        }
        return new(pairs, rows, stableCases);
    }

    private static (string Name, double Value)[] Metrics(Measured m)
    {
        var (pairs, autoNoMatch, probable) = (m.Pairs, m.AutoNoMatch, m.Probable);
        var quality = AnalysisQuality.Of(pairs.Select(p => p.Explanation).ToList(), [], 0);
        double Rate(int n, int d) => d == 0 ? double.NaN : (double)n / d;
        return
        [
            ("Duplicate Alert Rate", Rate(pairs.Count - pairs.Select(p => (p.Gc, p.Alert.Profile.ProfileKey)).Distinct().Count(), pairs.Count)),
            ("Candidate rows folded into one alert", Rate(m.Rows - pairs.Count, m.Rows)),
            ("Auto-NO_MATCH Precision", Rate(autoNoMatch.Count(p => p.Truth == false), autoNoMatch.Count)),
            ("Auto-MATCH Precision (no auto MATCH in Phase 1)", Rate(0, 0)),
            ("Review Rate", Rate(pairs.Count(p => p.Alert.PairResult == ScreeningAssessment.Review), pairs.Count)),
            ("Probable-Match Yield", Rate(probable.Count(p => p.Truth == true), probable.Count)),
            ("Evidence Completeness", Rate(pairs.Count(p => p.Explanation.Comparison.Count == 9), pairs.Count)),
            ("Decision Traceability", Rate(pairs.Count(p => p.Explanation.ReasonCodes.Count > 0 && p.Explanation.Summary.Conclusion.Length > 0), pairs.Count)),
            ("Missing rate (comparison cells)", quality.MissingRate ?? double.NaN),
            ("Ambiguous rate (comparison cells)", quality.UncertainRate ?? double.NaN),
            ("Conflict rate (comparison cells)", quality.ConflictRate ?? double.NaN),
            ("Re-adjudication Stability", Rate(m.StableCases, SamePerson.Count)),
        ];
    }

    [Fact]
    public void Golden_case_metrics()
    {
        var measured = Measure();
        var (pairs, _, stableCases) = measured;
        var (autoNoMatch, probable) = (measured.AutoNoMatch, measured.Probable);
        foreach (var (name, value) in Metrics(measured))
            TestContext.Current.TestOutputHelper?.WriteLine($"{name}: {(double.IsNaN(value) ? "n/a" : value.ToString("P0", System.Globalization.CultureInfo.InvariantCulture))}");

        Assert.All(autoNoMatch, p => Assert.False(p.Truth, $"{p.Gc} auto-closed a confirmed match"));
        Assert.All(pairs, p => Assert.Equal(9, p.Explanation.Comparison.Count));
        Assert.All(pairs, p => Assert.NotEmpty(p.Explanation.ReasonCodes));
        Assert.Equal(pairs.Count, pairs.Select(p => (p.Gc, p.Alert.Profile.ProfileKey)).Distinct().Count());
        Assert.Equal(SamePerson.Count, stableCases);

        Assert.Equal((4, 6), (pairs.Count(p => p.Alert.PairResult == ScreeningAssessment.Review), pairs.Count));
        Assert.Equal((2, 2), (probable.Count(p => p.Truth == true), probable.Count));
    }

    private static List<(string Gc, AlertResult Alert, IdentityScore Score)> ScoredPairs() =>
        SamePerson.Keys.SelectMany(gc => CaseAnalyzer.Analyze(TxtCaseReader.Read(GoldenCaseFiles.Folder(gc)), TestDates.AsOf).Alerts
            .Select(h => (gc, h, ScoringRule.Identity(h.Identity, !h.Profile.IsPersonRecord)))).ToList();

    [Theory]
    [InlineData("GC-01", "0", IdentityDecision.NoMatch)]
    [InlineData("GC-02", "0", IdentityDecision.Review)]
    [InlineData("GC-12", "0", IdentityDecision.Review)]
    [InlineData("GC-03", "8", IdentityDecision.ProbableMatch)]
    [InlineData("GC-11", "8", IdentityDecision.ProbableMatch)]
    public void Golden_case_scores(string gc, string total, IdentityDecision decision)
    {
        var pairs = ScoredPairs().Where(p => p.Gc == gc).ToList();
        Assert.NotEmpty(pairs);
        Assert.All(pairs, p => Assert.Equal((decimal.Parse(total, System.Globalization.CultureInfo.InvariantCulture), decision),
            (p.Score.Total, p.Alert.Identity.Decision)));
        Assert.All(pairs, p => Assert.Equal(gc == "GC-01" ? [ReasonCodes.ImpossibleAgeAtReportedEvent] : [], p.Score.Applied));
    }

    [Fact]
    public void GC03_quality_counts_cells_by_status_and_findings_by_code()
    {
        var input = TxtCaseReader.Read(GoldenCaseFiles.Folder("GC-03"));
        var a = CaseAnalyzer.Analyze(input, TestDates.AsOf);
        var q = AnalysisQuality.Of(ExplanationBuilder.Build(input, a).Alerts, input.Subject.Findings, a.NotEvaluatedProfiles.Count);

        Assert.Equal((1, 9, 4, 1, 0, 0), (q.Alerts, q.ComparisonCells, q.MissingCells, q.UncertainCells, q.ConflictCells, q.NotEvaluatedProfiles));
        Assert.Equal((4 / 9.0, 1 / 9.0, 0.0), (q.MissingRate!.Value, q.UncertainRate!.Value, q.ConflictRate!.Value));
        Assert.Equal(new Dictionary<string, int> { ["PLACEHOLDER_DASH"] = 1 }, q.FindingCounts);
    }
}

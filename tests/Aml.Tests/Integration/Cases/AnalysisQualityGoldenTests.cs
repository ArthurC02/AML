using Aml.Core.Cases;
using Aml.Core.Cases.Explanation;
using Aml.Core.Cases.State;
using Aml.Infra.Cases.Txt;

namespace Aml.Tests.Integration.Cases;

/// <summary>A Golden Case's analysis quality counts each finding key once per hit, by catalog key.</summary>
[Integration(typeof(AnalysisQuality))]
public class AnalysisQualityGoldenTests
{
    [Fact]
    public void Each_finding_key_counts_once_per_hit()
    {
        var input = TxtCaseReader.Read(GoldenCaseFiles.Folder("GC-11"));
        var golden = ExplanationBuilder.Build(input, CaseAnalyzer.Analyze(input, TestDates.AsOf)).Hits[0];
        var hit = golden with { DataQualityFindings = ["ENCODING_FALLBACK:a.txt", "ENCODING_FALLBACK:b.txt", "PLACEHOLDER_DASH"] };

        var q = AnalysisQuality.Of([hit, hit], ["SUBJECT_ONLY"], notEvaluated: 0);

        Assert.Equal(new Dictionary<string, int> { ["ENCODING_FALLBACK"] = 2, ["PLACEHOLDER_DASH"] = 2 }, q.FindingCounts);
    }
}

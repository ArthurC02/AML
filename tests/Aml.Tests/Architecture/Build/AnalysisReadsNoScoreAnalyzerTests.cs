using Aml.Analyzers;

namespace Aml.Tests.Architecture.Build;

[Architecture(typeof(AnalysisReadsNoScoreAnalyzer))]
public class AnalysisReadsNoScoreAnalyzerTests
{
    private const string Rules = "build/Aml.Analyzers/Rules/analysis-reads-no-score.txt";
    private const string Data = """
        name Scoring
        name EvidenceScore
        allow src/Aml.Core/Scoring/Score.cs
        allow src/Aml.Core/Explanation/Gone.cs
        analysis Aml.Core.Cases.CaseAnalyzer Analyze
        result Aml.Core.Cases.CaseAnalysis
        score Aml.Core.Scoring
        """;

    private const string Score = "namespace Aml.Core.Scoring;\npublic sealed class EvidenceScore { }";

    [Fact]
    public async Task Only_the_listed_files_name_the_score_and_the_analysis_neither_takes_nor_returns_it()
    {
        (string, string)[] sources =
        [
            ("src/Aml.Core/Scoring/Score.cs", Score),
            ("src/Aml.Core/Cases/CaseAnalyzer.cs", """
                namespace Aml.Core.Cases;
                public static class CaseAnalyzer { public static CaseAnalysis Analyze(Aml.Core.Cases.Input input) => null!; }
                public sealed class Input { }
                public sealed class CaseAnalysis { public Alert[] Alerts { get; } = []; }
                public sealed class Alert { public Aml.Core.Scoring.EvidenceScore? Score { get; } }
                """),
        ];

        Assert.Equal(
            [
                $"AML0012 {Rules}:4: src/Aml.Core/Explanation/Gone.cs is listed but does not name the score: remove its row",
                "AML0012 src/Aml.Core/Cases/CaseAnalyzer.cs:2: CaseAnalyzer.Analyze takes or returns Aml.Core.Scoring.EvidenceScore, of the score",
                "AML0012 src/Aml.Core/Cases/CaseAnalyzer.cs:5: src/Aml.Core/Cases/CaseAnalyzer.cs: EvidenceScore",
                "AML0012 src/Aml.Core/Cases/CaseAnalyzer.cs:5: src/Aml.Core/Cases/CaseAnalyzer.cs: Scoring",
            ],
            await AnalyzerRun.Diagnostics(new AnalysisReadsNoScoreAnalyzer(), "src/Aml.Core/", sources, [(Rules, Data)]));
    }

    [Fact]
    public async Task An_analysis_that_returns_no_score_passes_and_the_rule_reads_only_src()
    {
        (string, string)[] sources =
        [
            ("src/Aml.Core/Scoring/Score.cs", Score),
            ("src/Aml.Core/Explanation/Gone.cs", "class G { Aml.Core.Scoring.EvidenceScore? s; }"),
            ("src/Aml.Core/Cases/CaseAnalyzer.cs", """
                namespace Aml.Core.Cases;
                public static class CaseAnalyzer { public static CaseAnalysis Analyze(int input) => null!; }
                public sealed class CaseAnalysis { public string Id { get; } = ""; }
                """),
        ];

        Assert.Empty(await AnalyzerRun.Diagnostics(new AnalysisReadsNoScoreAnalyzer(), "src/Aml.Core/", sources, [(Rules, Data)]));
        Assert.Empty(await AnalyzerRun.Diagnostics(new AnalysisReadsNoScoreAnalyzer(), "tests/Aml.Tests/", [("tests/Aml.Tests/T.cs", "class T { Scoring s; }")], [(Rules, Data)]));
    }
}

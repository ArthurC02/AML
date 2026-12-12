using Aml.Analyzers;

namespace Aml.Tests.Architecture.Build;

[Architecture(typeof(AnalysisReadsNoDigestAnalyzer))]
public class AnalysisReadsNoDigestAnalyzerTests
{
    private const string Rules = "build/Aml.Analyzers/Rules/analysis-reads-no-digest.txt";
    private const string Data = """
        folder src/Aml.Core/Identity
        input src/Aml.Core/Cases/CaseAnalyzer.cs
        name Aml.Core.PublicText.NewsDigest
        member Aml.Core.PublicText.NewsDigest Cite
        analysis Aml.Core.Cases.CaseAnalyzer Analyze
        parameter Aml.Core.PublicText.NewsDigest
        service src/Aml.Services/CaseService.cs
        """;

    [Fact]
    public async Task The_deciding_code_names_no_digest_and_the_analysis_takes_none()
    {
        (string, string)[] sources =
        [
            ("src/Aml.Core/Identity/Rule.cs", "class Rule { string M(Aml.Core.PublicText.NewsDigest d) => d.Summary; }"),
            ("src/Aml.Core/Identity/Note.cs", "class Note { string M() => \"NewsDigest\"; } // x.Cite"),
            ("src/Aml.Core/Explanation/Builder.cs", "class Builder { string M(Aml.Core.PublicText.NewsDigest d) => d.Cite(); }"),
            ("src/Aml.Core/PublicText/NewsDigest.cs", "namespace Aml.Core.PublicText;\npublic sealed class NewsDigest { public string Cite() => \"\"; }"),
            ("src/Aml.Core/Cases/CaseAnalyzer.cs", """
                namespace Aml.Core.Cases;
                public static class CaseAnalyzer
                {
                    public static int Analyze(int input, Many<PublicText.NewsDigest> news) => 0;
                }
                public sealed class Many<T> { }
                """),
        ];
        (string, string)[] files = [(Rules, Data), ("src/Aml.Core/Aml.Core.csproj", "<Project />"), ("src/Aml.Services/Aml.Services.csproj", "<Project />")];

        Assert.Equal(
            [
                "AML0013 src/Aml.Core/Cases/CaseAnalyzer.cs:2: CaseAnalyzer.Analyze takes NewsDigest",
                "AML0013 src/Aml.Core/Cases/CaseAnalyzer.cs:4: src/Aml.Core/Cases/CaseAnalyzer.cs: NewsDigest",
                "AML0013 src/Aml.Core/Identity/Rule.cs:1: src/Aml.Core/Identity/Rule.cs: NewsDigest",
            ],
            await AnalyzerRun.Diagnostics(new AnalysisReadsNoDigestAnalyzer(), "src/Aml.Core/", sources, files));
    }

    [Theory]
    [InlineData("var stages = r.Value.Stage;\nvar a = CaseAnalyzer.Analyze(input, asOf, stages, x);", null)]
    [InlineData("var stages = r.Value.Digests;\nvar a = CaseAnalyzer.Analyze(input, asOf, stages, x);", "the analysis takes the stage readings alone: var stages = r.Value.Digests;")]
    [InlineData("var stages = r.Value.StageDigest;\nvar a = CaseAnalyzer.Analyze(input, asOf, stages, x);", "the analysis takes the stage readings alone: var stages = r.Value.StageDigest;")]
    [InlineData("var stages = r.Value.Stage;\nvar a = CaseAnalyzer.Analyze(input, digests, stages, x);", "the analysis takes input, asOf, stages first: CaseAnalyzer.Analyze(input, digests, stages, x);")]
    [InlineData("var a = CaseAnalyzer.Analyze(input, asOf, stages, x);", "expected var stages = …; and CaseAnalyzer.Analyze(…);")]
    public void The_case_service_gives_the_analysis_the_stage_readings_alone(string code, string? message) =>
        Assert.Equal(message, AnalysisReadsNoDigestAnalyzer.Service(code));

    [Fact]
    public async Task The_service_is_read_in_its_own_project()
    {
        (string, string)[] sources = [("src/Aml.Services/CaseService.cs", "class S { void M() { var stages = r.Digests; CaseAnalyzer.Analyze(input, asOf, stages, x); } }")];

        Assert.Equal(["AML0013 src/Aml.Services/CaseService.cs:1: src/Aml.Services/CaseService.cs: the analysis takes the stage readings alone: var stages = r.Digests;"],
            await AnalyzerRun.Diagnostics(new AnalysisReadsNoDigestAnalyzer(), "src/Aml.Services/", sources, [(Rules, Data)]));
    }
}

using System.Text.RegularExpressions;
using Aml.Analyzers;
using Microsoft.CodeAnalysis.Diagnostics;

namespace Aml.Tests.Architecture.Build;

// A rule whose data is missing, malformed or names nothing fails where it applies; it never passes unseen.
[Architecture(typeof(Repository), typeof(RuleFile))]
public class RuleDataTests
{
    private const string Core = "src/Aml.Core/";
    private const string Shared = "namespace Aml.Core.Shared { public class A { } }";
    private const string Analysis = "namespace Aml.Core.Cases { public static class CaseAnalyzer { public static CaseAnalysis Analyze(int input) => null!; } public sealed class CaseAnalysis { } }"
        + " namespace Aml.Core.Scoring { public sealed class ScoringRule { } }";

    [Theory]
    [InlineData(typeof(CoreNamespaceOrderAnalyzer), "AML0003", "core-namespace-order.txt")]
    [InlineData(typeof(ProjectReferencesAnalyzer), "AML0004", "project-references.txt")]
    [InlineData(typeof(DecidingNamesAnalyzer), "AML0008", "deciding-names.txt")]
    [InlineData(typeof(CoreAmbientAnalyzer), "AML0009", "core-ambient-uses.txt")]
    [InlineData(typeof(NestingDepthAnalyzer), "AML0010", "nesting-depth.txt")]
    [InlineData(typeof(TextCleaningAnalyzer), "AML0011", "text-cleaning.txt")]
    [InlineData(typeof(AnalysisReadsNoScoreAnalyzer), "AML0012", "analysis-reads-no-score.txt")]
    [InlineData(typeof(AnalysisReadsNoDigestAnalyzer), "AML0013", "analysis-reads-no-digest.txt")]
    [InlineData(typeof(IdentityReadsNoNewsTextAnalyzer), "AML0014", "identity-reads-no-news-text.txt")]
    [InlineData(typeof(SourceConditionsReadNoNewsTextAnalyzer), "AML0015", "source-conditions-read-no-news-text.txt")]
    [InlineData(typeof(TestLayoutAnalyzer), "AML0016", "test-layout.txt")]
    [InlineData(typeof(TestPyramidAnalyzer), "AML0017", "test-pyramid.txt")]
    [InlineData(typeof(ModuleMapAnalyzer), "AML0018", "test-layout.txt")]
    [InlineData(typeof(BuildSwitchesAnalyzer), "AML0020", "build-switches.txt")]
    [InlineData(typeof(SqlModulesAnalyzer), "AML0021", "sql-modules.txt")]
    [InlineData(typeof(AdapterNamesAnalyzer), "AML0022", "adapter-names.txt")]
    public async Task A_missing_rule_file_fails_the_project_the_rule_answers_in(Type analyzer, string id, string file) =>
        Assert.Equal([$"{id} :1: {Repository.RulesFolder}{file} is missing or has no row: the rule's data is required"],
            await AnalyzerRun.Diagnostics((DiagnosticAnalyzer)Activator.CreateInstance(analyzer)!, Core, [("src/Aml.Core/Shared/A.cs", Shared)], []));

    [Theory]
    [InlineData(typeof(CoreNamespaceOrderAnalyzer), "core-namespace-order.txt", "Shared\nScoring\nCases\nforbid Shared Gone\nallow src/Aml.Core/Shared/A.cs Codes.Add",
        "4: core-namespace-order.txt: a forbid row names a namespace not in the order: forbid Shared Gone|5: core-namespace-order.txt: allowed Codes.Add in src/Aml.Core/Shared/A.cs is no longer found: remove its row")]
    [InlineData(typeof(ProjectReferencesAnalyzer), "project-references.txt", "Aml.Core:\nAml.Gone:\nnever Aml.Core Aml.Nope",
        "2: project-references.txt lists Aml.Gone, which is no project under src/|3: project-references.txt: a never row names no project under src/: never Aml.Core Aml.Nope")]
    [InlineData(typeof(DecidingNamesAnalyzer), "deciding-names.txt", "src/Aml.Gone/ Shared\nsrc/Aml.Core/ Nope",
        "1: deciding-names.txt: no project under src/ holds src/Aml.Gone/|2: deciding-names.txt: Aml.Core.Nope is no namespace of Aml.Core")]
    [InlineData(typeof(CoreAmbientAnalyzer), "core-ambient-uses.txt", "System.IO src/Aml.Core/Shared/Gone.cs new StreamReader",
        "1: src/Aml.Core/Shared/Gone.cs: System.IO new StreamReader, listed but not used: remove its row")]
    [InlineData(typeof(NestingDepthAnalyzer), "nesting-depth.txt", "limit 2\nsrc/Aml.Core/Gone.cs 1 0",
        "2: src/Aml.Core/Gone.cs: no such file: remove its row")]
    [InlineData(typeof(TextCleaningAnalyzer), "text-cleaning.txt", "module src/Aml.Core/Gone.cs\nallow src/Aml.Core/Shared/A.cs nothing",
        "1: text-cleaning.txt: src/Aml.Core/Gone.cs: no such file: update its row|2: text-cleaning.txt: no rule of this name or character: allow src/Aml.Core/Shared/A.cs nothing")]
    [InlineData(typeof(AnalysisReadsNoScoreAnalyzer), "analysis-reads-no-score.txt",
        "name Gone\nanalysis Aml.Core.Cases.CaseAnalyzer Analyze\nresult Aml.Core.Cases.CaseAnalysis\nscore Aml.Core.Scoring",
        "1: analysis-reads-no-score.txt: Aml.Core declares no Gone: update its row")]
    [InlineData(typeof(AnalysisReadsNoDigestAnalyzer), "analysis-reads-no-digest.txt", "folder src/Aml.Core/Gone\nname Aml.Core.Shared.Gone\nmember Aml.Core.Shared.A Nope\nparameter Aml.Core.Nope.A\nanalysis Aml.Core.Cases.CaseAnalyzer Analyze",
        "1: analysis-reads-no-digest.txt: src/Aml.Core/Gone holds no compiled file: update its row|2: analysis-reads-no-digest.txt: Aml.Core declares no type Aml.Core.Shared.Gone: update its row"
        + "|3: analysis-reads-no-digest.txt: Aml.Core declares no Aml.Core.Shared.A.Nope: update its row|4: analysis-reads-no-digest.txt: Aml.Core declares no type Aml.Core.Nope.A: update its row")]
    [InlineData(typeof(IdentityReadsNoNewsTextAnalyzer), "identity-reads-no-news-text.txt", "folder src/Aml.Core/Shared\nadapter src/Aml.Core/Shared/Gone.cs",
        "2: identity-reads-no-news-text.txt: src/Aml.Core/Shared/Gone.cs: no such file of Aml.Core")]
    [InlineData(typeof(SourceConditionsReadNoNewsTextAnalyzer), "source-conditions-read-no-news-text.txt", "file src/Aml.Core/Screening/Gone.cs",
        "1: src/Aml.Core/Screening/Gone.cs: no such file: update its row")]
    [InlineData(typeof(TestLayoutAnalyzer), "test-layout.txt", "project tests/Gone/\nkind Unit Aml.Tests.UnitAttribute\ncontexts Cases\nhost Jobs\nbuild Aml.Analyzers\nsupport Aml.Tests",
        "1: test-layout.txt: tests/Gone/ is no project of the repository")]
    [InlineData(typeof(TestPyramidAnalyzer), "test-pyramid.txt", "project tests/Gone/\nIntegration >= 2 x E2E",
        "1: test-pyramid.txt: tests/Gone/ is no project of the repository")]
    [InlineData(typeof(AdapterNamesAnalyzer), "adapter-names.txt", "gemini src/Aml.Core/Gone/ src/Aml.Gone/",
        "1: adapter-names.txt: src/Aml.Core/Gone/: no such file or folder: update its row|1: adapter-names.txt: src/Aml.Gone/: no such file or folder: update its row")]
    public async Task A_row_that_names_nothing_fails(Type analyzer, string file, string data, string expected)
    {
        var rule = (DiagnosticAnalyzer)Activator.CreateInstance(analyzer)!;
        var id = rule.SupportedDiagnostics[0].Id;

        Assert.Equal(expected.Split('|').Select(e => $"{id} {(Regex.IsMatch(e, @"^\d+: ") ? Repository.RulesFolder + file : "")}:{e}"),
            await AnalyzerRun.Diagnostics(rule, Core, [("src/Aml.Core/Shared/A.cs", Shared), ("src/Aml.Core/Cases/CaseAnalyzer.cs", Analysis)],
                [(Repository.RulesFolder + file, data), ("src/Aml.Core/Aml.Core.csproj", "<Project />")]));
    }

    [Fact]
    public async Task The_analysis_gone_fails_the_score_and_the_digest_rules()
    {
        (string, string)[] files = [(Repository.RulesFolder + "analysis-reads-no-score.txt", "name A\nanalysis Aml.Core.Cases.CaseAnalyzer Analyze\nresult Aml.Core.Shared.A\nscore Aml.Core.Shared\nallow src/Aml.Core/Shared/A.cs")];

        Assert.Equal(["AML0012 build/Aml.Analyzers/Rules/analysis-reads-no-score.txt:2: analysis-reads-no-score.txt: Aml.Core.Cases.CaseAnalyzer is no type of Aml.Core"],
            await AnalyzerRun.Diagnostics(new AnalysisReadsNoScoreAnalyzer(), Core, [("src/Aml.Core/Shared/A.cs", Shared)], files));
    }

    [Theory]
    [InlineData(typeof(NestingDepthAnalyzer), "nesting-depth.txt", "src/Aml.Core/Shared/A.cs 1 0", ":1: nesting-depth.txt: no \"limit\" row")]
    [InlineData(typeof(NestingDepthAnalyzer), "nesting-depth.txt", "limit 2\nlimit 3", ":2: nesting-depth.txt: a second \"limit\" row")]
    [InlineData(typeof(NestingDepthAnalyzer), "nesting-depth.txt", "limit two", ":1: nesting-depth.txt: expected a number, not \"two\"")]
    [InlineData(typeof(TextCleaningAnalyzer), "text-cleaning.txt", "allow src/Aml.Core/Shared/A.cs", ":1: text-cleaning.txt: expected \"… …\": allow src/Aml.Core/Shared/A.cs")]
    [InlineData(typeof(TestPyramidAnalyzer), "test-pyramid.txt", "Integration >= 2 x E2E", ":1: test-pyramid.txt: no \"project\" row")]
    [InlineData(typeof(AnalysisReadsNoScoreAnalyzer), "analysis-reads-no-score.txt", "name Scoring\nanalysis Aml.Core.Cases.CaseAnalyzer Analyze\nscore Aml.Core.Scoring\nallow src/Aml.Core/Cases/CaseAnalyzer.cs",
        ":1: analysis-reads-no-score.txt: no \"result\" row")]
    [InlineData(typeof(AnalysisReadsNoDigestAnalyzer), "analysis-reads-no-digest.txt", "folder src/Aml.Core/Shared\nmember Cite", ":2: analysis-reads-no-digest.txt: expected 3 fields: member Cite")]
    [InlineData(typeof(BuildSwitchesAnalyzer), "build-switches.txt", "reference x\ncondition y\nattribute src/A.cs CA1001",
        ":3: build-switches.txt: expected \"attribute <file> <id> <reason>\": attribute src/A.cs CA1001")]
    [InlineData(typeof(AnalysisReadsNoDigestAnalyzer), "analysis-reads-no-digest.txt", "folder src/Aml.Core/Shared\nnmae NewsDigest",
        ":2: analysis-reads-no-digest.txt: a row of no known key (folder, input, name, member, analysis, parameter, service) or without a value: nmae NewsDigest")]
    public async Task Malformed_data_is_the_rules_error_at_its_row(Type analyzer, string file, string data, string expected)
    {
        var rule = (DiagnosticAnalyzer)Activator.CreateInstance(analyzer)!;

        Assert.Equal([$"{rule.SupportedDiagnostics[0].Id} {Repository.RulesFolder}{file}{expected}"],
            await AnalyzerRun.Diagnostics(rule, Core, [("src/Aml.Core/Shared/A.cs", Shared), ("src/Aml.Core/Cases/CaseAnalyzer.cs", Analysis)],
                [(Repository.RulesFolder + file, data), ("tests/Aml.Tests/Aml.Tests.csproj", "<Project />")]));
    }

    [Fact]
    public async Task A_project_reference_the_rule_cannot_read_is_its_error() =>
        Assert.Equal(["AML0004 src/Aml.Core/Aml.Core.csproj:1: src/Aml.Core/Aml.Core.csproj: a ProjectReference without Include (<ProjectReference Update=\"x\" />) is not read by this rule"],
            await AnalyzerRun.Diagnostics(new ProjectReferencesAnalyzer(), Core, [("src/Aml.Core/Shared/A.cs", Shared)],
                [(Repository.RulesFolder + "project-references.txt", "Aml.Core:"), ("src/Aml.Core/Aml.Core.csproj", "<Project><ItemGroup><ProjectReference Update=\"x\" /></ItemGroup></Project>")]));

    [Fact]
    public async Task A_project_without_the_repository_properties_fails()
    {
        Assert.Equal(["AML0019 :1: build_property.AmlRepositoryRoot and build_property.ProjectDir are required, the project under the root (Directory.Build.props): without them no AML rule runs"],
            await AnalyzerRun.Diagnostics(new WiringAnalyzer(), Core, [("src/Aml.Core/Shared/A.cs", Shared)], [], wired: false));
        Assert.Empty(await AnalyzerRun.Diagnostics(new WiringAnalyzer(), Core, [("src/Aml.Core/Shared/A.cs", Shared)], []));
    }
}

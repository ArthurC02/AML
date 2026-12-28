using Aml.Analyzers;
using Microsoft.CodeAnalysis.Text;

namespace Aml.Tests.Architecture.Build;

[Architecture(typeof(BuildSwitchesAnalyzer))]
public class BuildSwitchesAnalyzerTests
{
    private const string Name = BuildSwitchesAnalyzer.SuppressionName;
    private const string Condition = "'$(MSBuildProjectName)' != 'Aml.Analyzers'";
    private const string Reference = "<ProjectReference Include=\"$(MSBuildThisFileDirectory)build/Aml.Analyzers/Aml.Analyzers.csproj\" OutputItemType=\"Analyzer\" />";
    private const string Props = "<Project><ItemGroup Condition=\"" + Condition + "\">" + Reference + "</ItemGroup></Project>";

    private static readonly string[] Configs = [".editorconfig", "src/Aml.Core/Cases/.editorconfig", "src/Aml.Core/x.globalconfig"];
    private static readonly Switches Switches = new(new RuleFile("/repo/" + Repository.RulesFolder + BuildSwitchesAnalyzer.RuleFileName, SourceText.From(
        "reference build/Aml.Analyzers/Aml.Analyzers.csproj\ncondition " + Condition + "\nsetting RunAnalyzers\n"
        + "quiet NoWarn\nquiet WarningsNotAsErrors\nid AML\nid AD0001\nid S104\nid S138\noff src/Table.cs S104 one table\n"
        + "subset AmlTestModule\nsubset _AmlTestSubset tests/Aml.Tests/Aml.Tests.csproj\n")));
    private const string SubsetOnly = ": only harness/mutate.ps1 chooses a subset build of the tests";
    private const string ErrorAlone = ": it stays an error, but for a file with an off row in build-switches.txt";

    [Theory]
    [InlineData("src/Aml.Api/Aml.Api.csproj", "<Target Name=\"T\"><MSBuild Projects=\"a.csproj\" Properties=\"X=1;AmlTestModule = Cases\" /></Target>", "sets AmlTestModule")]
    [InlineData("tests/Aml.Tests/Directory.Build.targets", "<Target Name=\"T\"><Exec Command=\"x\" EnvironmentVariables=\"amltestmodule=Cases\" /></Target>", "sets AmlTestModule")]
    [InlineData("src/Aml.Api/Aml.Api.csproj", "<PropertyGroup><_AmlTestSubset>true</_AmlTestSubset></PropertyGroup>", "sets _AmlTestSubset")]
    [InlineData("tests/Aml.Tests/Aml.Tests.csproj", "<PropertyGroup><_AmlTestSubset>true</_AmlTestSubset></PropertyGroup>", null)]
    [InlineData("tests/Aml.Tests/Aml.Tests.csproj", "<PropertyGroup><AmlTestModule>Cases</AmlTestModule></PropertyGroup>", "sets AmlTestModule")]
    [InlineData("tests/Aml.Tests/Aml.Tests.csproj", "<ItemGroup><K Include=\"$(AmlTestModule)\" Condition=\"'$(AmlTestModule)'=='' and '$(XAmlTestModule)' != ''\" /></ItemGroup>", null)]
    [InlineData("tests/Aml.Tests/Aml.Tests.csproj", "<Target Name=\"T\"><MSBuild Projects=\"a.csproj\" Properties=\"XAmlTestModule=1\" /></Target>", null)]
    public void Only_the_subset_build_s_project_sets_a_subset_property(string path, string element, string? set) =>
        Assert.Equal(set is null ? [] : [(2, $"{path}: {set}{SubsetOnly}")], BuildSwitchesAnalyzer.Find(path, $"<Project>\n{element}\n</Project>", Switches));

    [Theory]
    [InlineData("tests/Aml.Tests/subset.globalconfig", "is_global = true\n\nBuild_Property._AmlTestSubset = true\n", 3, "_AmlTestSubset")]
    [InlineData("src/Aml.Core/.editorconfig", "[*.cs]\nbuild_property.AmlTestModule=Cases\n", 2, "AmlTestModule")]
    [InlineData(".editorconfig", "root = true\n[*.cs]\nindent_size = 4\n", 0, null)]
    public void No_analyzer_config_names_a_subset_property(string path, string text, int line, string? name) =>
        Assert.Equal(name is null ? [] : [(line, $"{path}: names build_property.{name}{SubsetOnly}")], BuildSwitchesAnalyzer.Find(path, text, Switches));

    [Theory]
    [InlineData("[src/**.cs]\ndotnet_diagnostic.AML0023.severity = none", "AML0023 to none")]
    [InlineData("[src/A.cs]\n  DotNet_Diagnostic.s104.Severity=Silent  ", "s104 to Silent")]
    [InlineData("[build/**.cs]\ndotnet_diagnostic.S138.severity : suggestion # later", "S138 to suggestion")]
    [InlineData("[*.cs] ; all\ndotnet_diagnostic.S138.severity = warning ; error", "S138 to warning")]
    [InlineData("[*.cs]\rdotnet_diagnostic.aml0001.severity = default", "aml0001 to default")]
    [InlineData("is_global = true\ndotnet_diagnostic.S104.severity = none", "S104 to none")]
    [InlineData("[tests/**.cs]\ndotnet_diagnostic.S104.severity = Error # a limit", null)]
    [InlineData("[*.cs]\n# dotnet_diagnostic.S104.severity = none", null)]
    [InlineData("[*.cs]\ndotnet_diagnostic.S1048.severity = none", null)]
    public void An_analyzer_config_sets_a_rule_of_ours_to_error_alone(string text, string? set) =>
        Assert.All(Configs, path =>
            Assert.Equal(set is null ? [] : [(2, $"{path}: sets {set}{ErrorAlone}")], BuildSwitchesAnalyzer.Find(path, text, Switches)));

    [Theory]
    [InlineData(".editorconfig", "src/Table.cs", "S104", false)]
    [InlineData(".editorconfig", "src/Table.cs", "S138", true)]
    [InlineData(".editorconfig", "src/*.cs", "S104", true)]
    [InlineData("src/.editorconfig", "src/Table.cs", "S104", true)]
    public void An_off_row_lets_off_its_one_file_and_rule_in_the_root_config(string path, string section, string id, bool fails) =>
        Assert.Equal(fails ? [(2, $"{path}: sets {id} to none{ErrorAlone}")] : [],
            BuildSwitchesAnalyzer.Find(path, $"[{section}]\ndotnet_diagnostic.{id}.severity = none", Switches));

    [Theory]
    [InlineData(".editorconfig", "root = true", false)]
    [InlineData("src/Aml.Core/.editorconfig", "root = false", false)]
    [InlineData("src/Aml.Core/.editorconfig", " Root : TRUE # own", true)]
    public void No_nested_analyzer_config_drops_the_sections_of_the_root(string path, string text, bool fails) =>
        Assert.Equal(fails ? [(1, $"{path}: root = true drops the severities the root .editorconfig sets")] : [], BuildSwitchesAnalyzer.Find(path, text, Switches));

    [Theory]
    [InlineData("<RunAnalyzers>false</RunAnalyzers>", "RunAnalyzers can switch the analyzers off")]
    [InlineData("<TreatWarningsAsErrors>false</TreatWarningsAsErrors>", "TreatWarningsAsErrors is false")]
    [InlineData("<NoWarn>$(NoWarn);aml0009</NoWarn>", "NoWarn names AML")]
    [InlineData("<WarningsNotAsErrors>AD0001</WarningsNotAsErrors>", "WarningsNotAsErrors names AD0001")]
    public void A_property_that_switches_the_rules_off_fails(string property, string message) =>
        Assert.Equal([(3, $"src/Aml.Api/Aml.Api.csproj: {message}")],
            BuildSwitchesAnalyzer.Find("src/Aml.Api/Aml.Api.csproj", $"<Project>\n<PropertyGroup>\n{property}\n</PropertyGroup>\n</Project>", Switches));

    [Theory]
    [InlineData("<Target Name=\"T\" BeforeTargets=\"CoreCompile\"><MSBuild Projects=\"a.csproj\" Properties=\"RunAnalyzers=false\" /></Target>",
        "RunAnalyzers can switch the analyzers off")]
    [InlineData("<Target Name=\"T\" BeforeTargets=\"CoreCompile\"><ItemGroup><Analyzer Remove=\"@(Analyzer)\" /></ItemGroup></Target>",
        "an Analyzer item Remove changes the analyzers a project runs")]
    [InlineData("<ItemGroup><Analyzer Update=\"@(Analyzer)\" Visible=\"false\" /></ItemGroup>", "an Analyzer item Update changes the analyzers a project runs")]
    [InlineData("<ItemGroup><ProjectReference Remove=\"$(AmlRepositoryRoot)build/Aml.Analyzers/Aml.Analyzers.csproj\" /></ItemGroup>",
        "the analyzers' reference is removed or changed")]
    [InlineData("<ItemGroup><Using Include=\"System.Diagnostics.CodeAnalysis." + Name + "Attribute\" Alias=\"S\" /></ItemGroup>",
        "names the " + Name + " attribute")]
    public void An_item_or_target_that_switches_the_rules_off_fails(string element, string message) =>
        Assert.Equal([(2, $"tests/Aml.Tests/Aml.Tests.csproj: {message}")],
            BuildSwitchesAnalyzer.Find("tests/Aml.Tests/Aml.Tests.csproj", $"<Project>\n{element}\n</Project>", Switches));

    [Theory]
    [InlineData(Props, null)]
    [InlineData("<Project><ItemGroup Condition=\"" + Condition + "\"></ItemGroup></Project>", "Directory.Build.props: no ProjectReference includes build/Aml.Analyzers/Aml.Analyzers.csproj")]
    [InlineData("<Project><ItemGroup Condition=\"'$(X)' == 'y'\">" + Reference + "</ItemGroup></Project>",
        "Directory.Build.props: the analyzers' reference stands under another condition than build-switches.txt's, or in a target")]
    [InlineData("<Project><Target Name=\"T\"><ItemGroup>" + Reference + "</ItemGroup></Target></Project>",
        "Directory.Build.props: the analyzers' reference stands under another condition than build-switches.txt's, or in a target")]
    public void The_root_build_file_holds_the_analyzers_under_their_one_condition(string props, string? message) =>
        Assert.Equal(message is null ? [] : [message], BuildSwitchesAnalyzer.Find("Directory.Build.props", props, Switches).Select(f => f.Message));

    [Fact]
    public void A_response_file_is_not_read() =>
        Assert.Equal([(1, "Directory.Build.rsp: a response file can set any property: none is read")],
            BuildSwitchesAnalyzer.Find("Directory.Build.rsp", "-p:Configuration=Debug", Switches));

    [Theory]
    [InlineData("[System.Diagnostics.CodeAnalysis." + Name + "(\"Design\", \"CA1001\", Justification = \"x\")] class C { }", "1 CA1001 True")]
    [InlineData("class C\n{\n    [" + Name + "(\n        \"Design\",\n        \"AML0009\")]\n    void M() { }\n}", "3 AML0009 False")]
    [InlineData("[" + Name + "(\"Design\", \"AML0023\", Justification = \"\")] class C { }", "1 AML0023 False")]
    [InlineData("using S = System.Diagnostics.CodeAnalysis." + Name + "Attribute;\n[S(\"Design\", \"AML\" + \"0009\")] class C { }", "1  False")]
    [InlineData("[assembly: Unconditional" + Name + "(\"Trimming\", \"IL2026\")]", "1 IL2026 False")]
    public void Each_naming_of_the_suppression_attribute_is_found_with_the_id_it_names_and_whether_it_gives_a_reason(string source, string expected) =>
        Assert.Equal([expected], BuildSwitchesAnalyzer.Suppressions(source).Select(s => $"{s.Line} {s.Id} {s.HasReason}"));

    [Theory]
    [InlineData("src/Aml.Core/Aml.Core.csproj", true)]
    [InlineData("tests/Aml.Tests/Directory.Build.targets", true)]
    [InlineData("Directory.Packages.props", true)]
    [InlineData("tools/Aml.StageEval/Aml.StageEval.csproj", false)]
    [InlineData("src/Aml.Core/Aml.Core.cs", false)]
    [InlineData(".editorconfig", true)]
    [InlineData("tests/Aml.Tests/subset.globalconfig", true)]
    [InlineData("tests/Aml.Tests/build.rsp", true)]
    [InlineData("tools/Aml.StageEval/.editorconfig", false)]
    [InlineData("src/Aml.Core/notes.config", false)]
    public void The_build_files_are_the_msbuild_and_analyzer_config_files_outside_tools(string path, bool expected) =>
        Assert.Equal(expected, BuildSwitchesAnalyzer.IsBuildFile(path));
}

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

    private static readonly Switches Switches = Switches.Read(new RuleFile("/repo/" + Repository.RulesFolder + BuildSwitchesAnalyzer.RuleFileName, SourceText.From(
        "reference build/Aml.Analyzers/Aml.Analyzers.csproj\ncondition " + Condition + "\nsetting RunAnalyzers\nsetting RunAnalyzersDuringBuild\nsetting RunCodeAnalysis\n"
        + "setting ImportDirectoryBuildProps\nsetting ImportDirectoryBuildTargets\nquiet NoWarn\nquiet WarningsNotAsErrors\nquiet WarningsAsMessages\nid AML\nid AD0001\n"
        + "subset AmlTestKind\nsubset AmlTestModule\nsubset _AmlTestSubset tests/Aml.Tests/Aml.Tests.csproj\n")));
    private const string SubsetOnly = ": only harness/mutate.ps1 chooses a subset build of the tests";

    [Theory]
    [InlineData("Directory.Build.targets", "<PropertyGroup><AmlTestKind>Unit</AmlTestKind></PropertyGroup>", "sets AmlTestKind")]
    [InlineData("src/Aml.Api/Aml.Api.csproj", "<Target Name=\"T\"><MSBuild Projects=\"a.csproj\" Properties=\"X=1;AmlTestModule = Cases\" /></Target>", "sets AmlTestModule")]
    [InlineData("tests/Aml.Tests/Directory.Build.targets", "<Target Name=\"T\"><Exec Command=\"x\" EnvironmentVariables=\"amltestkind=Unit\" /></Target>", "sets AmlTestKind")]
    [InlineData("src/Aml.Api/Aml.Api.csproj", "<PropertyGroup><_AmlTestSubset>true</_AmlTestSubset></PropertyGroup>", "sets _AmlTestSubset")]
    [InlineData("tests/Aml.Tests/Aml.Tests.csproj", "<PropertyGroup><_AmlTestSubset>true</_AmlTestSubset></PropertyGroup>", null)]
    [InlineData("tests/Aml.Tests/Aml.Tests.csproj", "<PropertyGroup><AmlTestModule>Cases</AmlTestModule></PropertyGroup>", "sets AmlTestModule")]
    [InlineData("tests/Aml.Tests/Aml.Tests.csproj", "<ItemGroup><K Include=\"$(AmlTestKind)\" Condition=\"'$(AmlTestModule)'=='' and '$(XAmlTestKind)' != ''\" /></ItemGroup>", null)]
    [InlineData("tests/Aml.Tests/Aml.Tests.csproj", "<Target Name=\"T\"><MSBuild Projects=\"a.csproj\" Properties=\"XAmlTestKind=1\" /></Target>", null)]
    public void Only_the_subset_build_s_project_sets_a_subset_property(string path, string element, string? set) =>
        Assert.Equal(set is null ? [] : [(2, $"{path}: {set}{SubsetOnly}")], BuildSwitchesAnalyzer.Find(path, $"<Project>\n{element}\n</Project>", Switches));

    [Theory]
    [InlineData(".editorconfig", "root = true\nbuild_property.AmlTestKind = Unit\n", 2, "AmlTestKind")]
    [InlineData("tests/Aml.Tests/subset.globalconfig", "is_global = true\n\nBuild_Property._AmlTestSubset = true\n", 3, "_AmlTestSubset")]
    [InlineData("src/Aml.Core/.editorconfig", "[*.cs]\nbuild_property.AmlTestModule=Cases\n", 2, "AmlTestModule")]
    [InlineData(".editorconfig", "root = true\n[*.cs]\naml_max_comment_percent = 10\n", 0, null)]
    public void No_analyzer_config_names_a_subset_property(string path, string text, int line, string? name) =>
        Assert.Equal(name is null ? [] : [(line, $"{path}: names build_property.{name}{SubsetOnly}")], BuildSwitchesAnalyzer.Find(path, text, Switches));

    [Theory]
    [InlineData("<RunAnalyzers>false</RunAnalyzers>", "RunAnalyzers can switch the analyzers off")]
    [InlineData("<RunAnalyzersDuringBuild>false</RunAnalyzersDuringBuild>", "RunAnalyzersDuringBuild can switch the analyzers off")]
    [InlineData("<RunCodeAnalysis>false</RunCodeAnalysis>", "RunCodeAnalysis can switch the analyzers off")]
    [InlineData("<ImportDirectoryBuildProps>false</ImportDirectoryBuildProps>", "ImportDirectoryBuildProps can switch the analyzers off")]
    [InlineData("<ImportDirectoryBuildTargets>false</ImportDirectoryBuildTargets>", "ImportDirectoryBuildTargets can switch the analyzers off")]
    [InlineData("<TreatWarningsAsErrors>false</TreatWarningsAsErrors>", "TreatWarningsAsErrors is false")]
    [InlineData("<NoWarn>$(NoWarn);aml0009</NoWarn>", "NoWarn names AML")]
    [InlineData("<WarningsNotAsErrors>AD0001</WarningsNotAsErrors>", "WarningsNotAsErrors names AD0001")]
    [InlineData("<WarningsAsMessages>AML0003</WarningsAsMessages>", "WarningsAsMessages names AML")]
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
    [InlineData("[System.Diagnostics.CodeAnalysis." + Name + "(\"Design\", \"CA1001\", Justification = \"x\")] class C { }", "1 CA1001")]
    [InlineData("class C\n{\n    [" + Name + "(\n        \"Design\",\n        \"AML0009\")]\n    void M() { }\n}", "3 AML0009")]
    [InlineData("using S = System.Diagnostics.CodeAnalysis." + Name + "Attribute;\n[S(\"Design\", \"AML\" + \"0009\")] class C { }", "1 ")]
    [InlineData("[assembly: Unconditional" + Name + "(\"Trimming\", \"IL2026\")]", "1 IL2026")]
    public void Each_naming_of_the_suppression_attribute_is_found_with_the_id_it_names(string source, string expected) =>
        Assert.Equal([expected], BuildSwitchesAnalyzer.Suppressions(source).Select(s => $"{s.Line} {s.Id}"));

    [Theory]
    [InlineData("src/Aml.Core/Aml.Core.csproj", true)]
    [InlineData("tests/Aml.Tests/Directory.Build.targets", true)]
    [InlineData("Directory.Packages.props", true)]
    [InlineData("tools/Aml.StageEval/Aml.StageEval.csproj", false)]
    [InlineData("src/Aml.Core/Aml.Core.cs", false)]
    [InlineData(".editorconfig", true)]
    [InlineData("tests/Aml.Tests/subset.globalconfig", true)]
    [InlineData("src/Aml.Api/build.targets", true)]
    [InlineData("src/Aml.Api/local.props", true)]
    [InlineData("tests/Aml.Tests/build.rsp", true)]
    [InlineData("tools/Aml.StageEval/.editorconfig", false)]
    [InlineData("src/Aml.Core/notes.config", false)]
    public void The_build_files_are_the_msbuild_and_analyzer_config_files_outside_tools(string path, bool expected) =>
        Assert.Equal(expected, BuildSwitchesAnalyzer.IsBuildFile(path));
}

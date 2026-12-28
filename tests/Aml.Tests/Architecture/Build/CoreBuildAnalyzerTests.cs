using Aml.Analyzers;

namespace Aml.Tests.Architecture.Build;

[Architecture(typeof(CoreBuildAnalyzer))]
public class CoreBuildAnalyzerTests
{
    private static readonly (string, string)[] Files =
    [
        ("src/Aml.Core/Aml.Core.csproj", "<Project Sdk=\"Microsoft.NET.Sdk.Web\">\n  <ItemGroup>\n    <PackageReference Include=\"Dapper\" />\n    <PackageReference Include=\"SonarAnalyzer.CSharp\" PrivateAssets=\"all\" />\n    <PackageReference Include=\"SonarAnalyzer.CSharp\" />\n    <Reference Include=\"Aml.Services\" />\n  </ItemGroup>\n</Project>"),
        ("Directory.Build.props", "<Project>\n  <ItemGroup>\n    <GlobalPackageReference Include=\"X\" />\n  </ItemGroup>\n</Project>"),
        ("Directory.Packages.props", "<Project><ItemGroup><PackageVersion Include=\"Dapper\" Version=\"1\" /></ItemGroup></Project>"),
        ("src/Aml.Infra/Aml.Infra.csproj", "<Project Sdk=\"Microsoft.NET.Sdk\"><ItemGroup><PackageReference Include=\"Dapper\" /></ItemGroup></Project>"),
        ("src/Directory.Build.props", "<Project />"),
    ];

    [Fact]
    public async Task Core_takes_no_package_builds_on_the_plain_sdk_and_no_build_file_under_src_adds_to_it() =>
        Assert.Equal(
            [
                "AML0005 Directory.Build.props:3: Directory.Build.props: GlobalPackageReference X",
                "AML0005 src/Aml.Core/Aml.Core.csproj:1: src/Aml.Core/Aml.Core.csproj: Aml.Core builds on Microsoft.NET.Sdk alone",
                "AML0005 src/Aml.Core/Aml.Core.csproj:3: src/Aml.Core/Aml.Core.csproj: PackageReference Dapper",
                "AML0005 src/Aml.Core/Aml.Core.csproj:5: src/Aml.Core/Aml.Core.csproj: PackageReference SonarAnalyzer.CSharp",
                "AML0005 src/Aml.Core/Aml.Core.csproj:6: src/Aml.Core/Aml.Core.csproj: Reference Aml.Services",
                "AML0005 src/Directory.Build.props:1: src/Directory.Build.props: no build file under src/",
            ],
            await AnalyzerRun.Diagnostics(new CoreBuildAnalyzer(), "src/Aml.Core/", [("src/Aml.Core/A.cs", "namespace Aml.Core.Shared;")], Files));

    [Fact]
    public async Task The_test_project_reports_the_build_file_under_src_alone() =>
        Assert.Equal(["AML0005 src/Directory.Build.props:1: src/Directory.Build.props: no build file under src/"],
            await AnalyzerRun.Diagnostics(new CoreBuildAnalyzer(), "tests/Aml.Tests/", [("tests/Aml.Tests/T.cs", "class T { }")], Files));

    [Fact]
    public async Task Another_project_takes_its_packages() =>
        Assert.Empty(await AnalyzerRun.Diagnostics(new CoreBuildAnalyzer(), "src/Aml.Infra/", [("src/Aml.Infra/T.cs", "class T { }")], Files));
}

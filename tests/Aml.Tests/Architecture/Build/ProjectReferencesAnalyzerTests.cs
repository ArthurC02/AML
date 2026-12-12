using Aml.Analyzers;

namespace Aml.Tests.Architecture.Build;

[Architecture(typeof(ProjectReferencesAnalyzer))]
public class ProjectReferencesAnalyzerTests
{
    private const string Rules = "build/Aml.Analyzers/Rules/project-references.txt";
    private const string Table = "Aml.Core:\nAml.Api: Aml.Core\nAml.Platform: Aml.Core\nnever Aml.Api Aml.Platform\n";
    private static readonly (string, string)[] Core = [("src/Aml.Core/A.cs", "namespace Aml.Core.Shared;")];

    private static (string, string) Project(string name, params string[] references) =>
        ($"src/{name}/{name}.csproj",
         $"<Project Sdk=\"Microsoft.NET.Sdk\"><ItemGroup>{string.Concat(references.Select(r => $"<ProjectReference Include=\"..\\{r}\\{r}.csproj\" />"))}</ItemGroup></Project>");

    [Fact]
    public async Task Projects_that_reference_exactly_their_rows_pass()
    {
        (string, string)[] files = [(Rules, Table), Project("Aml.Core"), Project("Aml.Api", "Aml.Core"), Project("Aml.Platform", "Aml.Core")];

        Assert.Empty(await AnalyzerRun.Diagnostics(new ProjectReferencesAnalyzer(), "src/Aml.Core/", Core, files));
    }

    [Fact]
    public async Task A_reference_off_its_row_a_project_without_a_row_and_a_row_without_a_project_fail()
    {
        (string, string)[] files =
        [
            (Rules, Table + "Aml.Gone: Aml.Core\n"), Project("Aml.Core"), Project("Aml.Api", "Aml.Core", "Aml.Platform"), Project("Aml.Platform", "Aml.Core"),
            Project("Aml.New", "Aml.Core"),
        ];

        Assert.Equal(
            [
                $"AML0004 {Rules}:2: Aml.Api references Aml.Core, Aml.Platform; its row lists Aml.Core",
                $"AML0004 {Rules}:4: Aml.Api reaches Aml.Platform through its project references",
                $"AML0004 {Rules}:5: project-references.txt lists Aml.Gone, which is no project under src/",
                "AML0004 src/Aml.New/Aml.New.csproj:1: Aml.New has no row in project-references.txt",
            ],
            await AnalyzerRun.Diagnostics(new ProjectReferencesAnalyzer(), "src/Aml.Core/", Core, files));
        Assert.Empty(await AnalyzerRun.Diagnostics(new ProjectReferencesAnalyzer(), "src/Aml.Api/", Core, files));
    }
}

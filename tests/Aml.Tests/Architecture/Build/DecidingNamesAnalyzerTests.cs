using Aml.Analyzers;

namespace Aml.Tests.Architecture.Build;

[Architecture(typeof(DecidingNamesAnalyzer))]
public class DecidingNamesAnalyzerTests
{
    private const string Rules = "build/Aml.Analyzers/Rules/deciding-names.txt";
    private const string Table = "src/Aml.Platform/ Cases\nsrc/Aml.Platform/ Screening\nsrc/Aml.Infra/Platform/ Codes\n";

    [Theory]
    [InlineData("src/Aml.Platform/", "src/Aml.Platform/R.cs", "using Aml.Core.Cases;", "src/Aml.Platform/R.cs names Aml.Core.Cases: Aml.Core.Cases")]
    [InlineData("src/Aml.Platform/", "src/Aml.Platform/R.cs", "class R { Core.Screening.Alert? h; }", "src/Aml.Platform/R.cs names Aml.Core.Screening: Core.Screening")]
    [InlineData("src/Aml.Platform/", "src/Aml.Platform/R.cs", "using Aml.Core.Cases.Conditions;", "src/Aml.Platform/R.cs names Aml.Core.Cases: Aml.Core.Cases")]
    [InlineData("src/Aml.Platform/", "src/Aml.Platform/R.cs", "class R { string S = \"Aml.Core.Cases\"; }", null)]
    [InlineData("src/Aml.Infra/", "src/Aml.Infra/Platform/P.cs", "using Aml.Core.Codes;", "src/Aml.Infra/Platform/P.cs names Aml.Core.Codes: Aml.Core.Codes")]
    [InlineData("src/Aml.Infra/", "src/Aml.Infra/Jobs/J.cs", "using Aml.Core.Codes;", null)]
    public async Task No_file_under_a_rows_path_names_its_namespace(string project, string path, string source, string? message)
    {
        var diagnostics = await AnalyzerRun.Diagnostics(new DecidingNamesAnalyzer(), project, [(path, source), (project + "Platform/Keep.cs", "class Keep { }")], [(Rules, Table)]);

        Assert.Equal(message is null ? [] : [$"AML0008 {path}:1: {message}"], diagnostics);
    }

    [Fact]
    public async Task The_project_file_is_read_as_written()
    {
        (string, string)[] files = [(Rules, Table), ("src/Aml.Platform/Aml.Platform.csproj", "<Project>\n  <Using Include=\"Aml.Core.Cases\" />\n</Project>")];

        Assert.Equal(["AML0008 src/Aml.Platform/Aml.Platform.csproj:2: src/Aml.Platform/Aml.Platform.csproj names Aml.Core.Cases: Aml.Core.Cases"],
            await AnalyzerRun.Diagnostics(new DecidingNamesAnalyzer(), "src/Aml.Platform/", [("src/Aml.Platform/R.cs", "class R { }")], files));
    }
}

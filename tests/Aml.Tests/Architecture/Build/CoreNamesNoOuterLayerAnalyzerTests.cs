using Aml.Analyzers;

namespace Aml.Tests.Architecture.Build;

[Architecture(typeof(CoreNamesNoOuterLayerAnalyzer))]
public class CoreNamesNoOuterLayerAnalyzerTests
{
    [Theory]
    [InlineData("using Aml.Services.Ports;\n", "Aml.Services")]
    [InlineData("class C { string S => $\"{global::Aml.Infra.X.Name}\"; }", "global::Aml.Infra")]
    [InlineData("class C { string S = \"Aml.Infra\"; } // Aml.Services", null)]
    [InlineData("class C { int Aml; int X => this.Aml.Services; }", null)]
    public async Task No_core_file_names_services_or_infra(string source, string? match)
    {
        var diagnostics = await AnalyzerRun.Diagnostics(new CoreNamesNoOuterLayerAnalyzer(), "src/Aml.Core/", [("src/Aml.Core/Shared/A.cs", source)], []);

        Assert.Equal(match is null ? [] : [$"AML0006 src/Aml.Core/Shared/A.cs:1: src/Aml.Core/Shared/A.cs: {match}"], diagnostics);
    }
}

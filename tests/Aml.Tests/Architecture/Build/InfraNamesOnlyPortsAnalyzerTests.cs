using Aml.Analyzers;

namespace Aml.Tests.Architecture.Build;

[Architecture(typeof(InfraNamesOnlyPortsAnalyzer))]
public class InfraNamesOnlyPortsAnalyzerTests
{
    [Theory]
    [InlineData("using Aml.Services.Ports;", null)]
    [InlineData("class S : Aml.Services.Ports.ICaseStore { }", null)]
    [InlineData("using Aml.Services;", "Aml.Services")]
    [InlineData("namespace Aml.Infra; class S { void M() => Services.CaseService.Run(); }", "Services")]
    [InlineData("class S { string Services = \"\"; int N => Services.Length; }", "Services")]
    [InlineData("class S { int N => store.Services.Count; }", null)]
    public async Task Infra_names_nothing_of_services_but_its_ports(string source, string? match)
    {
        var diagnostics = await AnalyzerRun.Diagnostics(new InfraNamesOnlyPortsAnalyzer(), "src/Aml.Infra/", [("src/Aml.Infra/Jobs/S.cs", source)], []);

        Assert.Equal(match is null ? [] : [$"AML0007 src/Aml.Infra/Jobs/S.cs:1: src/Aml.Infra/Jobs/S.cs: {match}"], diagnostics);
    }
}

using Aml.Analyzers;

namespace Aml.Tests.Architecture.Build;

[Architecture(typeof(SqlModulesAnalyzer))]
public class SqlModulesAnalyzerTests
{
    private const string Infra = "src/Aml.Infra/";
    private const string Rules = "build/Aml.Analyzers/Rules/sql-modules.txt";
    private const string Store = "src/Aml.Infra/Search/Persistence/SearchStore.cs";
    private const string WrongModule = "src/Aml.Infra/Search/Persistence/SearchStore.cs uses Job.Claim, a statement of module Job: it may use only module Search's statements";
    private const string Catalog = """
        <sqlCatalog xmlns="urn:aml:sql:v1" version="1">
          <module name="Job"><statement id="Job.Claim" kind="Update"><sql>x</sql></statement></module>
          <module name="Search"><statement id="Search.GetRun" kind="Select"><sql>x</sql></statement></module>
        </sqlCatalog>
        """;

    [Theory]
    [InlineData("src/Aml.Infra/Search/Persistence/SearchStore.cs", "class S { string K = \"Search.GetRun\"; }", null)]
    [InlineData("src/Aml.Infra/Search/Persistence/SearchStore.cs", "class S { string K = \"Job.Claim\"; }",
        "src/Aml.Infra/Search/Persistence/SearchStore.cs uses Job.Claim, a statement of module Job: it may use only module Search's statements")]
    [InlineData("src/Aml.Infra/Search/Other.cs", "class S { string K = \"Search.GetRun\"; }",
        "src/Aml.Infra/Search/Other.cs uses the SQL statement Search.GetRun but is not in sql-modules.txt: add its row with the module it owns")]
    [InlineData("src/Aml.Infra/Search/Other.cs", "class S { string A = \"Database:ConnectionString\", B = \"Search.Run\", C = \"Job.Claim.Old\"; }", null)]
    [InlineData("src/Aml.Infra/Search/Persistence/SearchStore.cs", "class S { string K = \"\"\"Job.Claim\"\"\"; }", WrongModule)]
    [InlineData("src/Aml.Infra/Search/Persistence/SearchStore.cs", "class S { string K = \"\"\"\n    Job.Claim\n    \"\"\"; }", WrongModule)]
    [InlineData("src/Aml.Infra/Search/Persistence/SearchStore.cs", "class S { void M() { var k = \"Job.Claim\"u8; } }", WrongModule)]
    [InlineData("src/Aml.Infra/Search/Persistence/SearchStore.cs", "class S { string K = $\"Job.Claim\"; }", WrongModule)]
    [InlineData("src/Aml.Infra/Search/Other.cs", "class S { string K = \"Job.\" + \"Claim\"; }",
        "src/Aml.Infra/Search/Other.cs builds a key of module Job from \"Job.\": a statement is named whole, as one literal")]
    [InlineData("src/Aml.Infra/Search/Other.cs", "class S { string K(string n) => $\"Job.{n}\"; }",
        "src/Aml.Infra/Search/Other.cs builds a key of module Job from \"Job.\": a statement is named whole, as one literal")]
    [InlineData("src/Aml.Infra/Search/Persistence/SearchStore.cs", "class S { public const string K = \"Search.GetRun\"; }",
        "src/Aml.Infra/Search/Persistence/SearchStore.cs keeps Search.GetRun in a field another file can read: a statement's key stays in the file that owns it")]
    public async Task A_file_uses_only_the_statements_of_its_module(string path, string source, string? message)
    {
        (string, string)[] sources = path == Store ? [(path, source)] : [(path, source), (Store, "class Store { string K = \"Search.GetRun\"; }")];
        var diagnostics = await AnalyzerRun.Diagnostics(new SqlModulesAnalyzer(), Infra, sources,
            [(Rules, Store + " Search"), (SqlModulesAnalyzer.Catalog, Catalog)]);

        Assert.Equal(message is null ? [] : [$"AML0021 {path}:1: {message}"], diagnostics);
    }

    [Fact]
    public async Task A_listed_file_that_uses_no_statement_fails() =>
        Assert.Equal([$"AML0021 {Rules}:1: {Store} uses no SQL statement: remove its row"],
            await AnalyzerRun.Diagnostics(new SqlModulesAnalyzer(), Infra, [(Store, "class Store { string K = \"Search.Run\"; }")],
                [(Rules, Store + " Search"), (SqlModulesAnalyzer.Catalog, Catalog)]));

    [Fact]
    public async Task A_row_naming_no_file_or_no_module_fails()
    {
        var diagnostics = await AnalyzerRun.Diagnostics(new SqlModulesAnalyzer(), "src/Aml.Core/", [("src/Aml.Core/A.cs", "class A { string K = \"Search.GetRun\"; }")],
            [(Rules, "src/Aml.Core/Gone.cs Search\nsrc/Aml.Core/A.cs Nope"), (SqlModulesAnalyzer.Catalog, Catalog)]);

        Assert.Equal([$"AML0021 {Rules}:1: sql-modules.txt: src/Aml.Core/Gone.cs: no such file: update its row",
            $"AML0021 {Rules}:2: sql-modules.txt: Nope is no module of {SqlModulesAnalyzer.Catalog}",
            "AML0021 src/Aml.Core/A.cs:1: src/Aml.Core/A.cs uses Search.GetRun, a statement of module Search: it may use only module Nope's statements"], diagnostics);
    }

    [Fact]
    public async Task The_catalog_is_required_under_src() =>
        Assert.Equal([$"AML0021 :1: {SqlModulesAnalyzer.Catalog} is required as an additional file (Directory.Build.props)"],
            await AnalyzerRun.Diagnostics(new SqlModulesAnalyzer(), Infra, [("src/Aml.Infra/A.cs", "class A { }")], [(Rules, "src/Aml.Infra/A.cs Job")]));

    [Fact]
    public async Task A_catalog_not_read_as_xml_fails_at_its_line()
    {
        var diagnostics = await AnalyzerRun.Diagnostics(new SqlModulesAnalyzer(), Infra, [(Store, "class S { }")],
            [(Rules, Store + " Search"), (SqlModulesAnalyzer.Catalog, "<sqlCatalog>\n<module name=\"Job\">\n</sqlCatalog>")]);

        Assert.StartsWith($"AML0021 {SqlModulesAnalyzer.Catalog}:3: {SqlModulesAnalyzer.Catalog}: not read as XML: ", Assert.Single(diagnostics));
    }
}

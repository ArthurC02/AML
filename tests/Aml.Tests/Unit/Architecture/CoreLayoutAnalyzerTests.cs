using Aml.Analyzers;

namespace Aml.Tests.Unit.Architecture;

public class CoreLayoutAnalyzerTests
{
    private const string NamespaceError = "expected exactly one file-scoped Aml.Core.<Name> namespace.";
    private const string UsingError = "using directives must precede the namespace.";

    [Theory]
    [InlineData("using System;\nnamespace Aml.Core.Shared;\nclass C { void M() { using var x = F(); } }", null, 0)]
    [InlineData("// namespace X;\nnamespace Aml.Core.Shared;\nclass C { }", null, 0)]
    [InlineData("namespace Aml.Core.Shared;\nusing System;\nclass C { }", UsingError, 27)]
    [InlineData("namespace Aml.Core;\nclass C { }", NamespaceError, 0)]
    [InlineData("namespace Aml.Core.Shared { class C { } }", NamespaceError, 0)]
    [InlineData("namespace Aml.Core.Shared;\nnamespace Aml.Core.Cases;", NamespaceError, 27)]
    [InlineData("class C { }", NamespaceError, 0)]
    public void A_core_file_has_one_file_scoped_namespace_and_no_import_after_it(string source, string? message, int index) =>
        Assert.Equal(message is null ? ((string, int)?)null : (message, index), CoreLayoutAnalyzer.Violation(CSharpText.Mask(source)));

    [Fact]
    public async Task Only_Aml_Core_files_are_read()
    {
        (string, string)[] sources = [("src/Aml.Core/Shared/A.cs", "class A { }"), ("src/Aml.Core/obj/G.cs", "class G { }")];

        Assert.Equal(
            [$"AML0002 src/Aml.Core/Shared/A.cs:1: src/Aml.Core/Shared/A.cs: {NamespaceError}"],
            await AnalyzerRun.Diagnostics(new CoreLayoutAnalyzer(), "src/Aml.Core/", sources, []));
        Assert.Empty(await AnalyzerRun.Diagnostics(new CoreLayoutAnalyzer(), "src/Aml.Infra/", [("src/Aml.Infra/A.cs", "class A { }")], []));
    }
}

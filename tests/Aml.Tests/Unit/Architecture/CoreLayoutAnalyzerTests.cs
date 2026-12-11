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
    public async Task Build_output_and_projects_outside_the_layout_are_not_read()
    {
        (string, string)[] sources = [("src/Aml.Core/Shared/A.cs", "class A { }"), ("src/Aml.Core/obj/G.cs", "class G { }")];

        Assert.Equal(
            [$"AML0002 src/Aml.Core/Shared/A.cs:1: src/Aml.Core/Shared/A.cs: {NamespaceError}"],
            await AnalyzerRun.Diagnostics(new CoreLayoutAnalyzer(), "src/Aml.Core/", sources, []));
        Assert.Empty(await AnalyzerRun.Diagnostics(new CoreLayoutAnalyzer(), "src/Aml.Api/", [("src/Aml.Api/A.cs", "class A { }")], []));
    }

    [Theory]
    [InlineData("src/Aml.Services/", "src/Aml.Services/Cases/A.cs", "namespace Aml.Services.Jobs;\nclass A { }", "namespace Aml.Services.Jobs is not its folder's, Aml.Services.Cases.")]
    [InlineData("src/Aml.Services/", "src/Aml.Services/Cases/A.cs", "namespace Aml.Services.Cases;\nclass A { }", null)]
    [InlineData("src/Aml.Services/", "src/Aml.Services/Cases/A.cs", "namespace Aml.Core.Cases;\nclass A { }", "expected exactly one file-scoped Aml.Services.<Name> namespace.")]
    [InlineData("src/Aml.Core/", "src/Aml.Core/Cases/State/A.cs", "namespace Aml.Core.Cases;\nclass A { }", "namespace Aml.Core.Cases is not its folder's, Aml.Core.Cases.State.")]
    [InlineData("src/Aml.Infra/", "src/Aml.Infra/Cases/Txt/A.cs", "namespace Aml.Infra.Txt;\nclass A { }", "namespace Aml.Infra.Txt is not its folder's, Aml.Infra.Cases.Txt.")]
    [InlineData("src/Aml.Infra/", "src/Aml.Infra/Cases/Txt/A.cs", "namespace Aml.Infra.Cases.Txt;\nclass A { }", null)]
    public async Task The_namespace_is_its_folder_in_core_services_and_infra(string project, string path, string source, string? message) =>
        Assert.Equal(message is null ? [] : [$"AML0002 {path}:1: {path}: {message}"],
            await AnalyzerRun.Diagnostics(new CoreLayoutAnalyzer(), project, [(path, source)], []));
}

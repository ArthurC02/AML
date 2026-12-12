using Aml.Analyzers;

namespace Aml.Tests.Architecture.Build;

[Architecture(typeof(CoreLayoutAnalyzer))]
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
        Assert.Empty(await AnalyzerRun.Diagnostics(new CoreLayoutAnalyzer(), "tests/Aml.Tests/", [("tests/Aml.Tests/A.cs", "class A { }")], []));
    }

    private const string CompositionRootError = "the composition root Program.cs is top-level statements and declares no namespace.";
    private const string TypeError = "the composition root Program.cs declares no type but public partial class Program;.";

    [Theory]
    [InlineData("src/Aml.Api/", "src/Aml.Api/Program.cs", "var x = 1;\npublic partial class Program;", null)]
    [InlineData("src/Aml.Platform/", "src/Aml.Platform/Program.cs", "var x = 1;\npublic partial class Program;", null)]
    [InlineData("src/Aml.Platform/", "src/Aml.Platform/Program.cs", "namespace Aml.Platform.Host;\nclass P { }", CompositionRootError)]
    [InlineData("src/Aml.Api/", "src/Aml.Api/Program.cs", "var x = 1; class C { }\npublic partial class Program;", TypeError)]
    [InlineData("src/Aml.Api/", "src/Aml.Api/Program.cs", "var x = 1; record R(int A);\npublic partial class Program;", TypeError)]
    [InlineData("src/Aml.Api/", "src/Aml.Api/Program.cs", "var x = 1; struct S { }\npublic partial class Program;", TypeError)]
    [InlineData("src/Aml.Platform/", "src/Aml.Platform/Program.cs", "var x = 1; enum E { A }\npublic partial class Program;", TypeError)]
    [InlineData("src/Aml.Platform/", "src/Aml.Platform/Program.cs", "var x = 1; interface I { }\npublic partial class Program;", TypeError)]
    [InlineData("src/Aml.Api/", "src/Aml.Api/Program.cs", "public partial class Program; public partial class Program;", TypeError)]
    [InlineData("src/Aml.Api/", "src/Aml.Api/Startup.cs", "var x = 1;", "expected exactly one file-scoped Aml.Api.<Name> namespace.")]
    [InlineData("src/Aml.Api/", "src/Aml.Api/Cases/Program.cs", "var x = 1;", "expected exactly one file-scoped Aml.Api.<Name> namespace.")]
    [InlineData("src/Aml.Hosting/", "src/Aml.Hosting/Program.cs", "var x = 1;", "expected exactly one file-scoped Aml.Hosting.<Name> namespace.")]
    public async Task Only_a_hosts_root_program_is_top_level_statements_in_no_namespace(string project, string path, string source, string? message) =>
        Assert.Equal(message is null ? [] : [$"AML0002 {path}:1: {path}: {message}"],
            await AnalyzerRun.Diagnostics(new CoreLayoutAnalyzer(), project, [(path, source)], []));

    [Theory]
    [InlineData("src/Aml.Services/", "src/Aml.Services/Cases/A.cs", "namespace Aml.Services.Jobs;\nclass A { }", "namespace Aml.Services.Jobs is not its folder's, Aml.Services.Cases.")]
    [InlineData("src/Aml.Services/", "src/Aml.Services/Cases/A.cs", "namespace Aml.Services.Cases;\nclass A { }", null)]
    [InlineData("src/Aml.Services/", "src/Aml.Services/Cases/A.cs", "namespace Aml.Core.Cases;\nclass A { }", "expected exactly one file-scoped Aml.Services.<Name> namespace.")]
    [InlineData("src/Aml.Core/", "src/Aml.Core/Cases/State/A.cs", "namespace Aml.Core.Cases;\nclass A { }", "namespace Aml.Core.Cases is not its folder's, Aml.Core.Cases.State.")]
    [InlineData("src/Aml.Infra/", "src/Aml.Infra/Cases/Txt/A.cs", "namespace Aml.Infra.Txt;\nclass A { }", "namespace Aml.Infra.Txt is not its folder's, Aml.Infra.Cases.Txt.")]
    [InlineData("src/Aml.Infra/", "src/Aml.Infra/Cases/Txt/A.cs", "namespace Aml.Infra.Cases.Txt;\nclass A { }", null)]
    [InlineData("src/Aml.Contracts/", "src/Aml.Contracts/Search/A.cs", "namespace Aml.Contracts.Search;\nclass A { }", null)]
    [InlineData("src/Aml.Api/", "src/Aml.Api/Cases/A.cs", "namespace Aml.Api.Endpoints;\nclass A { }", "namespace Aml.Api.Endpoints is not its folder's, Aml.Api.Cases.")]
    [InlineData("src/Aml.Hosting/", "src/Aml.Hosting/Host/A.cs", "namespace Aml.Hosting;\nclass A { }", "expected exactly one file-scoped Aml.Hosting.<Name> namespace.")]
    public async Task The_namespace_is_its_folder_in_every_project_under_src(string project, string path, string source, string? message) =>
        Assert.Equal(message is null ? [] : [$"AML0002 {path}:1: {path}: {message}"],
            await AnalyzerRun.Diagnostics(new CoreLayoutAnalyzer(), project, [(path, source)], []));
}

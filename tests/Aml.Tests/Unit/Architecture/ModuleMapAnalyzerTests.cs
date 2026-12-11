using Aml.Analyzers;

namespace Aml.Tests.Unit.Architecture;

public class ModuleMapAnalyzerTests
{
    private const string Layout = "project tests/Aml.Tests/\nlayers Unit\nmodules Identity\nsupport Aml.Tests\n";

    [Fact]
    public void The_product_folders_are_the_first_two_levels_below_src()
    {
        const string listed = @"Aml.Core\Core.csproj|Aml.Core\Identity\A.cs|Aml.Core\Identity\Data\b.json|Aml.Infra\PublicTextReading\Web\MainText\C.cs|Aml.Api\bin\Debug\x.dll|Aml.Api\obj\y.cs";

        Assert.Equal(["src/Aml.Core/Identity/", "src/Aml.Infra/PublicTextReading/"], ModuleMapAnalyzer.Folders(ModuleMapAnalyzer.Files(listed)));
    }

    [Fact]
    public async Task Every_product_folder_maps_every_line_matches_a_file_and_every_mapped_module_has_tests()
    {
        const string map = """
            # a comment
            src/Aml.Core/Identity/    Identity
            src/Aml.Infra/PublicTextReading/Web/Main    Pages
            src/Aml.Core/Codes/       shared,Gone
            """;
        (string, string)[] sources =
        [
            ("tests/Aml.Tests/Xunit.cs", TestLayoutAnalyzerTests.Fact),
            ("tests/Aml.Tests/T.cs", "namespace Aml.Tests.Unit.Identity { public class T { [Xunit.Fact] public void A() { } } }"),
        ];

        Assert.Equal(
            [
                "AML0018 harness/test-modules.txt:1: src/Aml.Infra/PublicTextReading/ maps to no module: add its line to harness/test-modules.txt",
                "AML0018 harness/test-modules.txt:3: Pages has no tests",
                "AML0018 harness/test-modules.txt:4: Gone has no tests",
                "AML0018 harness/test-modules.txt:4: src/Aml.Core/Codes/ matches no product file: update its line",
            ],
            await AnalyzerRun.Diagnostics(new ModuleMapAnalyzer(), "tests/Aml.Tests/", sources,
                [("harness/test-modules.txt", map), (Repository.RulesFolder + "test-layout.txt", Layout)],
                productFiles: @"Aml.Core\Identity\A.cs|Aml.Infra\PublicTextReading\Web\MainText\B.cs"));
    }

    [Fact]
    public async Task The_test_project_without_its_product_files_or_its_map_fails() =>
        Assert.Equal(
            ["AML0018 :1: build_property.AmlProductFiles is required (Directory.Build.props)"],
            await AnalyzerRun.Diagnostics(new ModuleMapAnalyzer(), "tests/Aml.Tests/", [], [(Repository.RulesFolder + "test-layout.txt", Layout)]));
}

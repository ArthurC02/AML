using Aml.Analyzers;

namespace Aml.Tests.Architecture.Build;

[Architecture(typeof(ModuleMapAnalyzer))]
public class ModuleMapAnalyzerTests
{
    private const string Layout = "project tests/Aml.Tests/\nkind Unit Aml.Tests.UnitAttribute\ncontexts IdentityAdjudication\nhost Jobs\nbuild Aml.Analyzers\nsupport Aml.Tests\n";

    [Fact]
    public void The_product_folders_are_the_first_two_levels_below_src_and_a_star_matches_one_segment()
    {
        const string listed = @"Aml.Core\Core.csproj|Aml.Core\Identity\A.cs|Aml.Core\Identity\Data\b.json|Aml.Infra\PublicTextReading\Web\MainText\C.cs|Aml.Api\bin\Debug\x.dll|Aml.Api\obj\y.cs";

        Assert.Equal(["src/Aml.Core/Identity/", "src/Aml.Infra/PublicTextReading/"], ModuleMapAnalyzer.Folders(ModuleMapAnalyzer.Files(listed)));
        Assert.Equal([true, true, false, true, false],
            new[] { ("src/*/Jobs/", "src/Aml.Infra/Jobs/JobStore.cs"), ("src/*/Jobs/", "src/Aml.Services/Jobs/"), ("src/*/Jobs/", "src/Aml.Infra/Cases/Jobs/X.cs"),
                ("Directory.Build.props", "Directory.Build.props"), ("src/Aml.Api/Program.cs", "src/Aml.Api/Host/Program.cs") }
                .Select(c => ModuleMapAnalyzer.Matches(c.Item1, c.Item2)));
    }

    [Fact]
    public async Task Every_product_folder_is_a_Context_or_maps_every_line_matches_a_file_and_every_mapped_module_has_tests()
    {
        const string map = """
            # a comment
            src/*/Jobs/                 Host
            src/Aml.Api/Program.cs      Host,Gone
            src/Aml.Core/Codes/         all
            build/                      Build
            """;
        (string, string)[] sources =
        [
            ("tests/Aml.Tests/Xunit.cs", TestLayoutAnalyzerTests.Fact),
            ("tests/Aml.Tests/T.cs", "namespace Aml.Tests.Unit.IdentityAdjudication { public class T { [Xunit.Fact] public void A() { } } }"),
            ("tests/Aml.Tests/H.cs", "namespace Aml.Tests.Unit.Host { public class H { [Xunit.Fact] public void A() { } } }"),
        ];

        Assert.Equal(
            [
                "AML0018 harness/test-modules.txt:1: src/Aml.Infra/PublicTextReading/ is no Context and maps to no module: add its line to harness/test-modules.txt",
                "AML0018 harness/test-modules.txt:3: Gone has no tests",
                "AML0018 harness/test-modules.txt:4: src/Aml.Core/Codes/ matches no product file: update its line",
                "AML0018 harness/test-modules.txt:5: Build has no tests",
            ],
            await AnalyzerRun.Diagnostics(new ModuleMapAnalyzer(), "tests/Aml.Tests/", sources,
                [("harness/test-modules.txt", map), (Repository.RulesFolder + "test-layout.txt", Layout)],
                productFiles: @"Aml.Core\IdentityAdjudication\A.cs|Aml.Infra\PublicTextReading\Web\MainText\B.cs|Aml.Infra\Jobs\J.cs|Aml.Api\Program.cs"));
    }

    // A subset build still checks the product folders against the map, but not which modules have tests.
    [Fact]
    public async Task A_subset_build_skips_only_the_modules_without_tests()
    {
        (string, string)[] sources = [("tests/Aml.Tests/Xunit.cs", TestLayoutAnalyzerTests.Fact)];
        (string, string)[] files = [("harness/test-modules.txt", "src/Aml.Infra/Gone/ Host\nbuild/ Build\n"), (Repository.RulesFolder + "test-layout.txt", Layout)];
        const string gone = "AML0018 harness/test-modules.txt:1: src/Aml.Infra/Gone/ matches no product file: update its line";

        Assert.Equal([gone],
            await AnalyzerRun.Diagnostics(new ModuleMapAnalyzer(), "tests/Aml.Tests/", sources, files, productFiles: @"Aml.Core\IdentityAdjudication\A.cs", subset: "true"));
        Assert.Equal(["AML0018 harness/test-modules.txt:1: Host has no tests", gone, "AML0018 harness/test-modules.txt:2: Build has no tests"],
            await AnalyzerRun.Diagnostics(new ModuleMapAnalyzer(), "tests/Aml.Tests/", sources, files, productFiles: @"Aml.Core\IdentityAdjudication\A.cs"));
    }

    [Fact]
    public async Task The_test_project_without_its_product_files_or_its_map_fails() =>
        Assert.Equal(
            ["AML0018 :1: build_property.AmlProductFiles is required (Directory.Build.props)"],
            await AnalyzerRun.Diagnostics(new ModuleMapAnalyzer(), "tests/Aml.Tests/", [], [(Repository.RulesFolder + "test-layout.txt", Layout)]));
}

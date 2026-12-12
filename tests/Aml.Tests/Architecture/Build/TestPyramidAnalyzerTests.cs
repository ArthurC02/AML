using Aml.Analyzers;

namespace Aml.Tests.Architecture.Build;

[Architecture(typeof(TestPyramidAnalyzer))]
public class TestPyramidAnalyzerTests
{
    private const string Rules = "build/Aml.Analyzers/Rules/test-pyramid.txt";
    private const string Data = "project tests/Aml.Tests/\nIntegration >= 2 x E2E\nUnit >= 3 x Integration\n";

    private static (string, string) Layer(string layer, int tests) =>
        ($"tests/Aml.Tests/{layer}.cs",
         $"namespace Aml.Tests.{layer}.Cases {{ public class T {{ {string.Concat(Enumerable.Range(0, tests).Select(i => $"[Xunit.Theory] public void T{i}() {{ }} "))}}} }}");

    // Unit 6, Integration 2, E2E 1 holds both ratios exactly; one test fewer below breaks the ratio above it.
    [Theory]
    [InlineData(6, 2, 1, new string[0])]
    [InlineData(5, 2, 1, new[] { "AML0017 " + Rules + ":3: Unit 5 vs Integration 2: Unit >= 3 x Integration" })]
    [InlineData(6, 1, 1, new[] { "AML0017 " + Rules + ":2: Integration 1 vs E2E 1: Integration >= 2 x E2E" })]
    [InlineData(6, 2, 0, new[] { "AML0017 " + Rules + ":2: Integration 2 vs E2E 0: Integration >= 2 x E2E" })]
    public async Task Each_layer_has_fewer_tests_than_the_one_below_it(int unit, int integration, int e2e, string[] expected)
    {
        (string, string)[] sources = [("tests/Aml.Tests/Xunit.cs", TestLayoutAnalyzerTests.Fact), Layer("Unit", unit), Layer("Integration", integration), Layer("E2E", e2e)];

        Assert.Equal(expected, await AnalyzerRun.Diagnostics(new TestPyramidAnalyzer(), "tests/Aml.Tests/", sources, [(Rules, Data)]));
    }

    // A subset build (_AmlTestSubset true, Aml.Tests.csproj) compiles some kinds only, so it judges no ratio; any other value
    // is the full build's.
    [Theory]
    [InlineData(null, true)]
    [InlineData("", true)]
    [InlineData(" ", true)]
    [InlineData("false", true)]
    [InlineData("true", false)]
    [InlineData(" True ", false)]
    public async Task Only_a_subset_build_skips_the_ratios(string? subset, bool judged)
    {
        (string, string)[] sources = [("tests/Aml.Tests/Xunit.cs", TestLayoutAnalyzerTests.Fact), Layer("Unit", 6)];
        string[] ratios = ["AML0017 " + Rules + ":2: Integration 0 vs E2E 0: Integration >= 2 x E2E", "AML0017 " + Rules + ":3: Unit 6 vs Integration 0: Unit >= 3 x Integration"];

        Assert.Equal(judged ? ratios : [], await AnalyzerRun.Diagnostics(new TestPyramidAnalyzer(), "tests/Aml.Tests/", sources, [(Rules, Data)], subset: subset));
    }
}

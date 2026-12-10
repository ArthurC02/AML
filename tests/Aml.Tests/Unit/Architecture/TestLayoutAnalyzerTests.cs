using Aml.Analyzers;

namespace Aml.Tests.Unit.Architecture;

public class TestLayoutAnalyzerTests
{
    internal const string Fact = "namespace Xunit { public class FactAttribute : System.Attribute { } public class TheoryAttribute : FactAttribute { } }";
    private const string Rules = "build/Aml.Analyzers/Rules/test-layout.txt";
    private const string Data = "project tests/Aml.Tests/\nlayers Unit E2E\nmodules Cases\nsupport Aml.Tests\n";

    [Fact]
    public async Task Every_test_class_is_in_a_known_layer_and_module()
    {
        (string, string)[] sources =
        [
            ("tests/Aml.Tests/Xunit.cs", Fact),
            ("tests/Aml.Tests/Tests.cs", """
                namespace Aml.Tests.Unit.Cases { public class Good { [Xunit.Fact] public void T() { } } }
                namespace Aml.Tests.E2E.Cases { public class Inherits : Base { } }
                namespace Aml.Tests { public abstract class Base { [Xunit.Theory] public void T() { } } public class Helper { } }
                namespace Aml.Tests.Unit.Gone { public class Module { [Xunit.Fact] public void T() { } } }
                namespace Aml.Tests.Other { public class Support { } }
                namespace Elsewhere { public class Hidden { [Xunit.Fact] public void T() { } } public class Plain { } }
                """),
        ];

        Assert.Equal(
            [
                "AML0016 tests/Aml.Tests/Tests.cs:3: Aml.Tests.Base is in no Aml.Tests.<Layer>.<Module> of test-layout.txt",
                "AML0016 tests/Aml.Tests/Tests.cs:4: Aml.Tests.Unit.Gone.Module is in no Aml.Tests.<Layer>.<Module> of test-layout.txt",
                "AML0016 tests/Aml.Tests/Tests.cs:5: Aml.Tests.Other.Support is in no Aml.Tests.<Layer>.<Module> of test-layout.txt",
                "AML0016 tests/Aml.Tests/Tests.cs:6: Elsewhere.Hidden is in no Aml.Tests.<Layer>.<Module> of test-layout.txt",
            ],
            await AnalyzerRun.Diagnostics(new TestLayoutAnalyzer(), "tests/Aml.Tests/", sources, [(Rules, Data)]));
        Assert.Equal(["AML0016 build/Aml.Analyzers/Rules/test-layout.txt:3: test-layout.txt: no test class is in Unit: update its row"],
            await AnalyzerRun.Diagnostics(new TestLayoutAnalyzer(), "tests/Aml.Tests/",
                [sources[0], ("tests/Aml.Tests/Good.cs", "namespace Aml.Tests.Unit.Cases { public class Good { [Xunit.Fact] public void T() { } } }")],
                [(Rules, "project tests/Aml.Tests/\nlayers Unit\nmodules Cases Unit\nsupport Aml.Tests\n")]));
        Assert.Empty(await AnalyzerRun.Diagnostics(new TestLayoutAnalyzer(), "src/Aml.Core/", sources, [(Rules, Data), ("tests/Aml.Tests/Aml.Tests.csproj", "<Project />")]));
    }
}

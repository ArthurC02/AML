extern alias platform;
using Aml.Analyzers;
using Microsoft.CodeAnalysis.Text;
using platform::Aml.Platform.Host;

namespace Aml.Tests.Architecture.Build;

[Architecture(typeof(TestLayoutAnalyzer))]
public class TestLayoutAnalyzerTests
{
    internal const string Fact = "namespace Xunit { public class FactAttribute : System.Attribute { } public class TheoryAttribute : FactAttribute { } }";
    private const string Tags = "namespace Aml.Tests { public class UnitAttribute : System.Attribute { public UnitAttribute(params System.Type[] o) { } }"
        + " public class EndToEndAttribute : System.Attribute { public EndToEndAttribute(params System.Type[] o) { } } }"
        + " namespace Aml.Core.Cases { public class A { } } namespace Aml.Services.Jobs { public class J { } }";
    private const string Rules = "build/Aml.Analyzers/Rules/test-layout.txt";
    private const string Data = "project tests/Aml.Tests/\nkind Unit Aml.Tests.UnitAttribute\nkind E2E Aml.Tests.EndToEndAttribute\ncontexts Cases\nhost Jobs\nbuild Aml.Analyzers\nsupport Aml.Tests\n";

    [Fact]
    public async Task Every_test_class_is_in_a_known_kind_and_module_and_tagged_with_its_kind_and_objects_of_its_module()
    {
        (string, string)[] sources =
        [
            ("tests/Aml.Tests/Xunit.cs", Fact),
            ("tests/Aml.Tests/Tags.cs", Tags),
            ("tests/Aml.Tests/Tests.cs", """
                namespace Aml.Tests.Unit.Cases { [Unit(typeof(Aml.Core.Cases.A))] public class Good { [Xunit.Fact] public void T() { } } }
                namespace Aml.Tests.E2E.Host { [EndToEnd(typeof(Aml.Services.Jobs.J))] public class Inherits : Base { } }
                namespace Aml.Tests { public abstract class Base { [Xunit.Theory] public void T() { } } public class Helper { } }
                namespace Aml.Tests.Unit.Gone { [Unit(typeof(Aml.Core.Cases.A))] public class Module { [Xunit.Fact] public void T() { } } }
                namespace Aml.Tests.Other { public class Support { } }
                namespace Elsewhere { public class Hidden { [Xunit.Fact] public void T() { } } public class Plain { } }
                namespace Aml.Tests.Unit.Cases { public class Untagged { [Xunit.Fact] public void T() { } } }
                namespace Aml.Tests.Unit.Cases { [EndToEnd(typeof(Aml.Core.Cases.A))] public class Kind { [Xunit.Fact] public void T() { } } }
                namespace Aml.Tests.Unit.Cases { [Unit(typeof(Aml.Services.Jobs.J))] public class Foreign { [Xunit.Fact] public void T() { } } }
                namespace Aml.Tests.Unit.Cases { [Unit(typeof(Aml.Core.Cases.A)), EndToEnd(typeof(Aml.Core.Cases.A))] public class Two { [Xunit.Fact] public void T() { } } }
                namespace Aml.Tests.Unit.Cases { [Unit(typeof(Aml.Core.Cases.A))] public class Outer { [Xunit.Fact] public void T() { } public class Inner { [Xunit.Fact] public void U() { } } } }
                namespace Aml.Tests.Unit.Cases { [Unit(typeof(Aml.Core.Cases.A))] public abstract class TaggedBase { [Xunit.Fact] public void T() { } } public class FromTaggedBase : TaggedBase { } }
                namespace Aml.Tests.Unit.Cases { [Unit(typeof(G))] public class Global { [Xunit.Fact] public void T() { } } }
                namespace Aml.Tests.Unit.Cases { [Unit(typeof(System.String))] public class NoModule { [Xunit.Fact] public void T() { } } }
                public class G { }
                """),
        ];
        const string tags = "not one of Aml.Tests.UnitAttribute, Aml.Tests.EndToEndAttribute";

        Assert.Equal(
            [
                "AML0016 build/Aml.Analyzers/Rules/test-layout.txt:4: test-layout.txt: no test class is in Build: update its row",
                $"AML0016 tests/Aml.Tests/Tests.cs:10: Aml.Tests.Unit.Cases.Two: carries 2 tag attributes, {tags}",
                $"AML0016 tests/Aml.Tests/Tests.cs:11: Aml.Tests.Unit.Cases.Outer.Inner: carries 0 tag attributes, {tags}",
                $"AML0016 tests/Aml.Tests/Tests.cs:12: Aml.Tests.Unit.Cases.FromTaggedBase: carries 0 tag attributes, {tags}",
                "AML0016 tests/Aml.Tests/Tests.cs:13: Aml.Tests.Unit.Cases.Global: its object G is of module none, its namespace of Cases",
                "AML0016 tests/Aml.Tests/Tests.cs:14: Aml.Tests.Unit.Cases.NoModule: its object string is of module none, its namespace of Cases",
                "AML0016 tests/Aml.Tests/Tests.cs:3: Aml.Tests.Base is in no Aml.Tests.<Kind>.<Module> of test-layout.txt",
                "AML0016 tests/Aml.Tests/Tests.cs:4: Aml.Tests.Unit.Gone.Module is in no Aml.Tests.<Kind>.<Module> of test-layout.txt",
                "AML0016 tests/Aml.Tests/Tests.cs:5: Aml.Tests.Other.Support is in no Aml.Tests.<Kind>.<Module> of test-layout.txt",
                "AML0016 tests/Aml.Tests/Tests.cs:6: Elsewhere.Hidden is in no Aml.Tests.<Kind>.<Module> of test-layout.txt",
                $"AML0016 tests/Aml.Tests/Tests.cs:7: Aml.Tests.Unit.Cases.Untagged: carries 0 tag attributes, {tags}",
                "AML0016 tests/Aml.Tests/Tests.cs:8: Aml.Tests.Unit.Cases.Kind: its tag is of kind E2E, its namespace of Unit",
                "AML0016 tests/Aml.Tests/Tests.cs:9: Aml.Tests.Unit.Cases.Foreign: its object Aml.Services.Jobs.J is of module Host, its namespace of Cases",
            ],
            await AnalyzerRun.Diagnostics(new TestLayoutAnalyzer(), "tests/Aml.Tests/", sources, [(Rules, Data)]));
        Assert.Equal(
            [
                "AML0016 build/Aml.Analyzers/Rules/test-layout.txt:2: test-layout.txt: no test class is in Unit: update its row",
                "AML0016 build/Aml.Analyzers/Rules/test-layout.txt:4: test-layout.txt: no test class is in Build: update its row",
                "AML0016 build/Aml.Analyzers/Rules/test-layout.txt:4: test-layout.txt: no test class is in Host: update its row",
            ],
            await AnalyzerRun.Diagnostics(new TestLayoutAnalyzer(), "tests/Aml.Tests/",
                [sources[0], sources[1], ("tests/Aml.Tests/Good.cs", "namespace Aml.Tests.E2E.Cases { [EndToEnd(typeof(Aml.Core.Cases.A))] public class Good { [Xunit.Fact] public void T() { } } }")],
                [(Rules, "project tests/Aml.Tests/\nkind Unit Aml.Tests.UnitAttribute\nkind E2E Aml.Tests.EndToEndAttribute\ncontexts Cases\nhost Jobs\nbuild Aml.Cases\nsupport Aml.Tests\n")]));
        Assert.Empty(await AnalyzerRun.Diagnostics(new TestLayoutAnalyzer(), "src/Aml.Core/", sources, [(Rules, Data), ("tests/Aml.Tests/Aml.Tests.csproj", "<Project />")]));
    }

    // A subset build (Aml.Tests.csproj) compiles Support, Synthetic and the folders chosen, so a folder's types, members and
    // namespace are named only in its own namespace, in any build; a cref is not read, a same-name Support type is Support's.
    // Data has test classes in Unit and E2E of Cases only, so a full build also finds no test class in Build and Host.
    [Theory]
    [InlineData(null, true)]
    [InlineData("", true)]
    [InlineData("true", false)]
    public async Task A_test_folder_s_types_and_members_are_named_only_in_its_own_namespace(string? subset, bool counted)
    {
        (string, string)[] sources =
        [
            ("tests/Aml.Tests/Xunit.cs", Fact),
            ("tests/Aml.Tests/Tags.cs", Tags),
            ("tests/Aml.Tests/Unit.cs", """
                namespace Aml.Tests.Unit.Cases {
                [Unit(typeof(Aml.Core.Cases.A))] public class Own { [Xunit.Fact] public void T() { _ = new Helper(); _ = nameof(Own); _ = Value; }
                  internal sealed class Helper { } public const int Value = 1; public const string Text = "t"; public static int Field = 2; public static int Prop => 3; }
                public static class OwnExtensions { public static int Twice(this int x) => 2 * x; }
                public abstract class Base { } }
                """),
            ("tests/Aml.Tests/E2E.cs", """
                using Aml.Tests.Unit.Cases;
                using O = Aml.Tests.Unit.Cases.Own;
                namespace Aml.Tests.E2E.Cases {
                /// <summary><see cref="Own"/></summary>
                [EndToEnd(typeof(Aml.Core.Cases.A))] public class Other { [Xunit.Fact] public void T() { _ = new System.Collections.Generic.List<Own>(); _ = 1.Twice(); _ = Own.Value; _ = Own.Field; _ = Own.Prop; _ = new Own.Helper(); _ = new Helper(); } }
                public class Derived : Base { }
                [System.Obsolete(Own.Text)] public class Marked { } }
                """),
            ("tests/Aml.Tests/Support.cs", "namespace Aml.Tests { public class Helper { } public static class Shared { public static object Make() => new Unit.Cases.Own(); } }"),
            ("tests/Aml.Tests/obj/GlobalUsings.g.cs", "// <auto-generated/>\nglobal using Aml.Tests.Unit.Cases;"),
        ];
        const string own = "Aml.Tests.Unit.Cases.Own", e2e = " is used in Aml.Tests.E2E.Cases: a test folder uses only Support, Synthetic and its own types";
        string[] uses =
        [
            "AML0016 tests/Aml.Tests/E2E.cs:1: Aml.Tests.Unit.Cases" + e2e,
            $"AML0016 tests/Aml.Tests/E2E.cs:2: {own}{e2e}",
            .. Enumerable.Repeat($"AML0016 tests/Aml.Tests/E2E.cs:5: {own}{e2e}", 5),
            $"AML0016 tests/Aml.Tests/E2E.cs:5: {own}.Field{e2e}",
            $"AML0016 tests/Aml.Tests/E2E.cs:5: {own}.Helper{e2e}",
            $"AML0016 tests/Aml.Tests/E2E.cs:5: {own}.Prop{e2e}",
            $"AML0016 tests/Aml.Tests/E2E.cs:5: {own}.Value{e2e}",
            $"AML0016 tests/Aml.Tests/E2E.cs:5: {own}Extensions.Twice{e2e}",
            $"AML0016 tests/Aml.Tests/E2E.cs:6: Aml.Tests.Unit.Cases.Base{e2e}",
            $"AML0016 tests/Aml.Tests/E2E.cs:7: {own}{e2e}",
            $"AML0016 tests/Aml.Tests/E2E.cs:7: {own}.Text{e2e}",
            $"AML0016 tests/Aml.Tests/Support.cs:1: {own} is used in Aml.Tests: a test folder uses only Support, Synthetic and its own types",
            "AML0016 tests/Aml.Tests/obj/GlobalUsings.g.cs:2: Aml.Tests.Unit.Cases is used in the global namespace: a test folder uses only Support, Synthetic and its own types",
        ];
        string[] empty =
        [
            "AML0016 build/Aml.Analyzers/Rules/test-layout.txt:4: test-layout.txt: no test class is in Build: update its row",
            "AML0016 build/Aml.Analyzers/Rules/test-layout.txt:4: test-layout.txt: no test class is in Host: update its row",
        ];

        string[] expected = counted ? [.. empty, .. uses] : uses;

        Assert.Equal(expected, await AnalyzerRun.Diagnostics(new TestLayoutAnalyzer(), "tests/Aml.Tests/", sources, [(Rules, Data)], subset: subset));
    }

    [Fact]
    public void The_tag_attributes_derive_a_namespace_s_module_by_the_rule_the_build_reads()
    {
        var path = Path.Combine(RepositoryRoot(), "build", "Aml.Analyzers", "Rules", TestLayoutAnalyzer.RuleFileName);
        var rule = TestModuleRule.From(new RuleFile(path, SourceText.From(File.ReadAllText(path))));
        Type[] assemblies = [typeof(Core.Cases.CaseAnalyzer), typeof(AmlJson), typeof(Services.Cases.CaseService), typeof(Infra.Cases.Persistence.CaseStore),
            typeof(Hosting.Host.HostSetup), typeof(Api.Cases.CaseSchemas), typeof(PlatformProblemTexts), typeof(Repository)];
        var namespaces = assemblies.SelectMany(a => a.Assembly.GetTypes()).Select(t => t.Namespace)
            .Concat(["Aml.Core", "Aml.Tests.Unit.Cases", "Other.Cases.X", "Aml.Analyzers.Rules", "Aml.AnalyzersX", null]).Distinct().ToList();

        Assert.Equal(namespaces.Select(rule.Of), namespaces.Select(TestModules.Of));
        Assert.Equal(rule.Contexts, TestModules.Contexts);
        Assert.Equal(rule.Host, TestModules.Host);
        Assert.Equal(TestModules.Build, rule.Build);
    }

    private static string RepositoryRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (!File.Exists(Path.Combine(dir.FullName, "Aml.slnx"))) dir = dir.Parent!;
        return dir.FullName;
    }
}

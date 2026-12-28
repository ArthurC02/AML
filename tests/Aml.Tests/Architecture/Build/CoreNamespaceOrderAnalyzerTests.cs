using Aml.Analyzers;

namespace Aml.Tests.Architecture.Build;

[Architecture(typeof(CoreNamespaceOrderAnalyzer))]
public class CoreNamespaceOrderAnalyzerTests
{
    private const string Rules = "build/Aml.Analyzers/Rules/core-namespace-order.txt";

    private static readonly (string, string)[] Sources =
    [
        ("src/Aml.Core/Shared/A.cs", """
            namespace Aml.Core.Shared;
            public class A
            {
                static System.Collections.Generic.List<int> Normalization = new();
                void M() { Normalization.Add(1); }
                Aml.Core.Normalization.B? b;
            }
            """),
        ("src/Aml.Core/Normalization/B.cs", "using Aml.Core.Shared;\nnamespace Aml.Core.Normalization;\npublic class B { A? a; }"),
        ("src/Aml.Core/Screening/C.cs", "namespace Aml.Core.Screening;\npublic class C { }"),
        ("src/Aml.Core/Screening/Stage/S.cs", "namespace Aml.Core.Screening.Stage;\npublic class S { C? c; }"),
        ("src/Aml.Core/Extra/E.cs", "namespace Aml.Core.Extra;\npublic class E { }"),
        ("src/Aml.Core/Root.cs", "namespace Aml.Core;\npublic class Root { }"),
    ];

    [Fact]
    public async Task Each_namespace_uses_only_those_before_it_and_every_namespace_is_listed() =>
        Assert.Equal(
            [
                $"AML0003 {Rules}:5: core-namespace-order.txt lists Gone, which no type of Aml.Core declares",
                $"AML0003 {Rules}:6: core-namespace-order.txt lists Gone 2 times",
                $"AML0003 {Rules}:6: core-namespace-order.txt lists Gone, which no type of Aml.Core declares",
                "AML0003 src/Aml.Core/Extra/E.cs:2: Aml.Core.Extra is not in core-namespace-order.txt: place it in the order",
                "AML0003 src/Aml.Core/Normalization/B.cs:1: Aml.Core.Normalization may not use Aml.Core.Shared: Aml.Core.Shared",
                "AML0003 src/Aml.Core/Normalization/B.cs:3: Aml.Core.Normalization may not use Aml.Core.Shared: Aml.Core.Shared.A",
                "AML0003 src/Aml.Core/Root.cs:2: Root is a type of Aml.Core itself: place it in a namespace of core-namespace-order.txt",
                "AML0003 src/Aml.Core/Screening/Stage/S.cs:2: Aml.Core.Screening.Stage may not use Aml.Core.Screening: Aml.Core.Screening.C",
                "AML0003 src/Aml.Core/Shared/A.cs:6: Aml.Core.Shared may not use Aml.Core.Normalization: Aml.Core.Normalization.B",
            ],
            await AnalyzerRun.Diagnostics(new CoreNamespaceOrderAnalyzer(), "src/Aml.Core/", Sources,
                [(Rules, "Shared\nNormalization\nScreening.Stage\nScreening\nGone\nGone\nforbid Normalization Shared\n")]));

    [Theory]
    [InlineData("using Aml.Core.Late;", "", "Aml.Core.Late")]
    [InlineData("using L = Aml.Core.Late.T;", "", "Aml.Core.Late.T")]
    [InlineData("using static Aml.Core.Late.T;", "", "Aml.Core.Late.T")]
    [InlineData("", "global::Aml.Core.Late.T? t;", "Aml.Core.Late.T")]
    [InlineData("", "Late.T? t;", "Aml.Core.Late.T")]
    [InlineData("", "System.Collections.Generic.List<Core . @Late.T>? t;", "Aml.Core.Late.T")]
    [InlineData("", "string s = $\"{nameof(L\\u0061te.T)}\";", "Aml.Core.Late.T")]
    [InlineData("", "[Late.Mark] int i;", "Aml.Core.Late.MarkAttribute")]
    [InlineData("", "string s = \"Aml.Core.Late.T\"; // Late.T", null)]
    public async Task Every_form_of_a_name_is_held_to_the_order(string import, string member, string? used) =>
        Assert.Equal(used is null ? [] : [$"AML0003 src/Aml.Core/Early/E.cs:1: Aml.Core.Early may not use Aml.Core.Late: {used}"],
            await AnalyzerRun.Diagnostics(new CoreNamespaceOrderAnalyzer(), "src/Aml.Core/",
                [
                    ("src/Aml.Core/Early/E.cs", $"{import} namespace Aml.Core.Early; public class E {{ {member}\n}}"),
                    ("src/Aml.Core/Late/T.cs", "namespace Aml.Core.Late;\npublic class T { }\npublic class MarkAttribute : System.Attribute { }"),
                ],
                [(Rules, "Early\nLate\n")]));

    [Theory]
    [InlineData("Early\nLate.Part\nLate.Rest", true)]
    [InlineData("Late.Part\nEarly\nLate.Rest", false)]
    public async Task A_parent_namespace_without_types_stands_where_its_first_nested_one_does(string order, bool fails) =>
        Assert.Equal(fails ? ["AML0003 src/Aml.Core/Early/E.cs:1: Aml.Core.Early may not use Aml.Core.Late: Aml.Core.Late"] : [],
            await AnalyzerRun.Diagnostics(new CoreNamespaceOrderAnalyzer(), "src/Aml.Core/",
                [
                    ("src/Aml.Core/Early/E.cs", "using Aml.Core.Late;\nnamespace Aml.Core.Early;\npublic class E { }"),
                    ("src/Aml.Core/Late/Part/T.cs", "namespace Aml.Core.Late.Part;\npublic class T { }"),
                    ("src/Aml.Core/Late/Rest/R.cs", "namespace Aml.Core.Late.Rest;\npublic class R { }"),
                ],
                [(Rules, order)]));

    [Fact]
    public async Task A_global_using_of_the_projects_own_namespace_fails_the_one_made_from_the_project_file_included() =>
        Assert.Equal(["AML0003 src/Aml.Core/obj/Aml.Core.GlobalUsings.g.cs:2: a global using of Aml.Core.Shared: each file names what it uses"],
            await AnalyzerRun.Diagnostics(new CoreNamespaceOrderAnalyzer(), "src/Aml.Core/",
                [
                    ("src/Aml.Core/Shared/A.cs", "namespace Aml.Core.Shared;\npublic class A { }"),
                    ("src/Aml.Core/obj/Aml.Core.GlobalUsings.g.cs", "// <auto-generated/>\nglobal using Aml.Core.Shared;\nglobal using System;"),
                ],
                [(Rules, "Shared\n")]));

    [Theory]
    [InlineData("Services", "services")]
    [InlineData("Infra", "infra")]
    [InlineData("Contracts", "contracts")]
    [InlineData("Hosting", "hosting")]
    [InlineData("Api", "api")]
    [InlineData("Platform", "platform")]
    public async Task A_missing_order_fails_its_project(string root, string rule) =>
        Assert.Equal([$"AML0003 :1: build/Aml.Analyzers/Rules/{rule}-namespace-order.txt is missing or has no row: the rule's data is required"],
            await AnalyzerRun.Diagnostics(new CoreNamespaceOrderAnalyzer(), $"src/Aml.{root}/",
                [($"src/Aml.{root}/Host/H.cs", $"namespace Aml.{root}.Host;\npublic class H {{ }}")], [(Rules, "Host\n")]));

    [Fact]
    public async Task The_composition_root_names_every_folder_and_a_cross_cutting_folder_names_no_context() =>
        Assert.Equal(
            ["AML0003 src/Aml.Api/Host/H.cs:2: Aml.Api.Host may not use Aml.Api.Cases: Aml.Api.Cases.C"],
            await AnalyzerRun.Diagnostics(new CoreNamespaceOrderAnalyzer(), "src/Aml.Api/",
                [
                    ("src/Aml.Api/Program.cs", "using Aml.Api.Cases;\nusing Aml.Api.Host;\nvar c = new C();\nvar h = new H();\npublic partial class Program;"),
                    ("src/Aml.Api/Host/H.cs", "namespace Aml.Api.Host;\npublic class H { Cases.C? c; }"),
                    ("src/Aml.Api/Cases/C.cs", "using Aml.Api.Host;\nnamespace Aml.Api.Cases;\npublic class C { H? h; }"),
                ],
                [("build/Aml.Analyzers/Rules/api-namespace-order.txt", "Host\nCases\n"), (Rules, "Shared\n")]));

    [Theory]
    [InlineData("Low\nLow.Child\nLowX\nHigh\nHigh.Part\nHighX\n", "")]
    [InlineData("Low\nLow.Child\nLowX\nHigh\nHigh.Part\nHighX\nforbid High Low\n", "High/H.cs:2 High Low.Child.K|High/Part/P.cs:2 High.Part Low.L")]
    [InlineData("Low.Child\nHigh\nHigh.Part\nHighX\nLowX\nLow\n", "High/H.cs:3 High LowX.X|High/Part/P.cs:2 High.Part Low.L|HighX/Y.cs:2 HighX Low.L")]
    public async Task A_forbid_row_covers_the_nested_namespaces_of_both_sides_and_an_order_row_only_its_own(string order, string expected)
    {
        (string, string)[] sources =
        [
            ("src/Aml.Core/Low/L.cs", "namespace Aml.Core.Low;\npublic class L { }"),
            ("src/Aml.Core/Low/Child/K.cs", "namespace Aml.Core.Low.Child;\npublic class K { }"),
            ("src/Aml.Core/LowX/X.cs", "namespace Aml.Core.LowX;\npublic class X { }"),
            ("src/Aml.Core/High/H.cs", "namespace Aml.Core.High;\npublic class H { Low.Child.K? k;\nLowX.X? x; }"),
            ("src/Aml.Core/High/Part/P.cs", "namespace Aml.Core.High.Part;\npublic class P { Low.L? l; }"),
            ("src/Aml.Core/HighX/Y.cs", "namespace Aml.Core.HighX;\npublic class Y { Low.L? l; }"),
        ];
        var lines = expected.Split('|', StringSplitOptions.RemoveEmptyEntries).Select(e => e.Split(' '))
            .Select(e => $"AML0003 src/Aml.Core/{e[0]}: Aml.Core.{e[1]} may not use Aml.Core.{e[2][..e[2].LastIndexOf('.')]}: Aml.Core.{e[2]}");

        Assert.Equal(lines, await AnalyzerRun.Diagnostics(new CoreNamespaceOrderAnalyzer(), "src/Aml.Core/", sources, [(Rules, order)]));
    }
}

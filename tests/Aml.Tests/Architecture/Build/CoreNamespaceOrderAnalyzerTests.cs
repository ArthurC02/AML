using Aml.Analyzers;

namespace Aml.Tests.Architecture.Build;

[Architecture(typeof(CoreNamespaceOrderAnalyzer))]
public class CoreNamespaceOrderAnalyzerTests
{
    private const string Rules = "build/Aml.Analyzers/Rules/core-namespace-order.txt";
    private const string Order = "Shared\nNormalization\nScreening.Stage\nScreening\nGone\nforbid Normalization Shared\n";
    private const string Allow = "allow src/Aml.Core/Shared/A.cs Normalization.Add\n";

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
    ];

    private static readonly (string, string) Project = ("src/Aml.Core/Aml.Core.csproj",
        "<Project Sdk=\"Microsoft.NET.Sdk\">\n  <ItemGroup>\n    <Using Include=\"Aml.Core.Shared\" />\n  </ItemGroup>\n</Project>");

    [Fact]
    public async Task Each_namespace_uses_only_those_before_it_and_every_namespace_is_listed()
    {
        Assert.Equal(
            [
                $"AML0003 {Rules}:5: core-namespace-order.txt lists Gone, which no type of Aml.Core declares",
                "AML0003 src/Aml.Core/Aml.Core.csproj:3: src/Aml.Core/Aml.Core.csproj: <Using Include=\"Aml.Core.Shared\" />",
                "AML0003 src/Aml.Core/Extra/E.cs:2: Aml.Core.Extra is not in core-namespace-order.txt: place it in the order",
                "AML0003 src/Aml.Core/Normalization/B.cs:1: src/Aml.Core/Normalization/B.cs: Aml.Core.Normalization may not use Aml.Core.Shared: using Aml.Core.Shared;",
                "AML0003 src/Aml.Core/Screening/Stage/S.cs:2: src/Aml.Core/Screening/Stage/S.cs: Aml.Core.Screening.Stage may not use Aml.Core.Screening: C",
                "AML0003 src/Aml.Core/Shared/A.cs:6: src/Aml.Core/Shared/A.cs: Aml.Core.Shared may not use Aml.Core.Normalization: Aml.Core.Normalization.B",
            ],
            await AnalyzerRun.Diagnostics(new CoreNamespaceOrderAnalyzer(), "src/Aml.Core/", Sources, [(Rules, Order + Allow), Project]));
    }

    [Fact]
    public async Task The_services_order_holds_its_folders_and_its_root_holds_no_type()
    {
        (string, string)[] sources =
        [
            ("src/Aml.Services/Jobs/J.cs", "using Aml.Services.Cases;\nnamespace Aml.Services.Jobs;\npublic class J { C? c; }"),
            ("src/Aml.Services/Cases/C.cs", "using Aml.Services.Jobs;\nnamespace Aml.Services.Cases;\npublic class C { J? j; }"),
            ("src/Aml.Services/Extra/E.cs", "namespace Aml.Services.Extra;\npublic class E { }"),
            ("src/Aml.Services/Root.cs", "namespace Aml.Services;\npublic class Root { }"),
        ];
        (string, string) project = ("src/Aml.Services/Aml.Services.csproj",
            "<Project Sdk=\"Microsoft.NET.Sdk\">\n  <ItemGroup>\n    <Using Include=\"Aml.Services.Jobs\" />\n  </ItemGroup>\n</Project>");

        Assert.Equal(
            [
                "AML0003 src/Aml.Services/Aml.Services.csproj:3: src/Aml.Services/Aml.Services.csproj: <Using Include=\"Aml.Services.Jobs\" />",
                "AML0003 src/Aml.Services/Extra/E.cs:2: Aml.Services.Extra is not in services-namespace-order.txt: place it in the order",
                "AML0003 src/Aml.Services/Jobs/J.cs:1: src/Aml.Services/Jobs/J.cs: Aml.Services.Jobs may not use Aml.Services.Cases: using Aml.Services.Cases;",
                "AML0003 src/Aml.Services/Root.cs:2: Root is a type of Aml.Services itself: place it in a namespace of services-namespace-order.txt",
            ],
            await AnalyzerRun.Diagnostics(new CoreNamespaceOrderAnalyzer(), "src/Aml.Services/", sources,
                [("build/Aml.Analyzers/Rules/services-namespace-order.txt", "Jobs\nCases\n"), (Rules, Order), project]));
    }

    [Fact]
    public async Task A_missing_services_order_fails_the_services_project() =>
        Assert.Equal(["AML0003 :1: build/Aml.Analyzers/Rules/services-namespace-order.txt is missing or has no row: the rule's data is required"],
            await AnalyzerRun.Diagnostics(new CoreNamespaceOrderAnalyzer(), "src/Aml.Services/",
                [("src/Aml.Services/Jobs/J.cs", "namespace Aml.Services.Jobs;\npublic class J { }")], [(Rules, Order)]));

    [Fact]
    public async Task The_infra_order_keeps_a_cross_cutting_folder_from_a_context() =>
        Assert.Equal(
            ["AML0003 src/Aml.Infra/Persistence/D.cs:1: src/Aml.Infra/Persistence/D.cs: Aml.Infra.Persistence may not use Aml.Infra.Cases.Txt: using Aml.Infra.Cases.Txt;"],
            await AnalyzerRun.Diagnostics(new CoreNamespaceOrderAnalyzer(), "src/Aml.Infra/",
                [
                    ("src/Aml.Infra/Persistence/D.cs", "using Aml.Infra.Cases.Txt;\nnamespace Aml.Infra.Persistence;\npublic class D { R? r; }"),
                    ("src/Aml.Infra/Cases/Txt/R.cs", "using Aml.Infra.Persistence;\nnamespace Aml.Infra.Cases.Txt;\npublic class R { D? d; }"),
                ],
                [("build/Aml.Analyzers/Rules/infra-namespace-order.txt", "Persistence\nCases.Txt\n"), (Rules, Order)]));

    [Fact]
    public async Task A_missing_infra_order_fails_the_infra_project() =>
        Assert.Equal(["AML0003 :1: build/Aml.Analyzers/Rules/infra-namespace-order.txt is missing or has no row: the rule's data is required"],
            await AnalyzerRun.Diagnostics(new CoreNamespaceOrderAnalyzer(), "src/Aml.Infra/",
                [("src/Aml.Infra/Jobs/J.cs", "namespace Aml.Infra.Jobs;\npublic class J { }")], [(Rules, Order)]));

    [Theory]
    [InlineData("Contracts", "contracts")]
    [InlineData("Hosting", "hosting")]
    [InlineData("Api", "api")]
    [InlineData("Platform", "platform")]
    public async Task A_missing_order_fails_its_project(string root, string rule) =>
        Assert.Equal([$"AML0003 :1: build/Aml.Analyzers/Rules/{rule}-namespace-order.txt is missing or has no row: the rule's data is required"],
            await AnalyzerRun.Diagnostics(new CoreNamespaceOrderAnalyzer(), $"src/Aml.{root}/",
                [($"src/Aml.{root}/Host/H.cs", $"namespace Aml.{root}.Host;\npublic class H {{ }}")], [(Rules, Order)]));

    [Fact]
    public async Task The_composition_root_names_every_folder_and_a_cross_cutting_folder_names_no_context() =>
        Assert.Equal(
            ["AML0003 src/Aml.Api/Host/H.cs:1: src/Aml.Api/Host/H.cs: Aml.Api.Host may not use Aml.Api.Cases: using Aml.Api.Cases;"],
            await AnalyzerRun.Diagnostics(new CoreNamespaceOrderAnalyzer(), "src/Aml.Api/",
                [
                    ("src/Aml.Api/Program.cs", "using Aml.Api.Cases;\nusing Aml.Api.Host;\nvar c = new C();\nvar h = new H();\npublic partial class Program;"),
                    ("src/Aml.Api/Host/H.cs", "using Aml.Api.Cases;\nnamespace Aml.Api.Host;\npublic class H { C? c; }"),
                    ("src/Aml.Api/Cases/C.cs", "using Aml.Api.Host;\nnamespace Aml.Api.Cases;\npublic class C { H? h; }"),
                ],
                [("build/Aml.Analyzers/Rules/api-namespace-order.txt", "Host\nCases\n"), (Rules, Order)]));

    [Theory]
    [InlineData("Core", "core", "Web", false)]
    [InlineData("Core", "core", "Late", true)]
    [InlineData("Services", "services", "Web", false)]
    [InlineData("Services", "services", "Late", true)]
    [InlineData("Infra", "infra", "Web", false)]
    [InlineData("Infra", "infra", "Late", true)]
    [InlineData("Contracts", "contracts", "Late", true)]
    [InlineData("Hosting", "hosting", "Late", true)]
    [InlineData("Api", "api", "Web", false)]
    [InlineData("Api", "api", "Late", true)]
    [InlineData("Platform", "platform", "Late", true)]
    public async Task A_sibling_named_relative_to_the_enclosing_namespace_is_held_to_the_order(string root, string rule, string sibling, bool reported)
    {
        var file = $"src/Aml.{root}/Reading/Platform/P.cs";
        (string, string)[] sources =
        [
            (file, $"namespace Aml.{root}.Reading.Platform;\npublic class P {{ {sibling}.T? t; }}"),
            ($"src/Aml.{root}/Reading/Web/T.cs", $"namespace Aml.{root}.Reading.Web;\npublic class T {{ }}"),
            ($"src/Aml.{root}/Reading/Late/T.cs", $"namespace Aml.{root}.Reading.Late;\npublic class T {{ }}"),
        ];
        string[] expected = reported ? [$"AML0003 {file}:2: {file}: Aml.{root}.Reading.Platform may not use Aml.{root}.Reading.Late: Late.T"] : [];
        Assert.Equal(expected,
            await AnalyzerRun.Diagnostics(new CoreNamespaceOrderAnalyzer(), $"src/Aml.{root}/", sources,
                [($"build/Aml.Analyzers/Rules/{rule}-namespace-order.txt", "Reading.Web\nReading.Platform\nReading.Late\n")]));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_forbid_row_covers_the_namespaces_nested_under_each_side_and_an_order_row_does_not(bool forbid)
    {
        (string, string)[] sources =
        [
            ("src/Aml.Core/Low/L.cs", "namespace Aml.Core.Low;\npublic class L { Aml.Core.Low.Child.K? k; }"),
            ("src/Aml.Core/Low/Child/K.cs", "namespace Aml.Core.Low.Child;\npublic class K { }"),
            ("src/Aml.Core/High/H.cs", "using Aml.Core.Low.Child;\nnamespace Aml.Core.High;\npublic class H { K? k; }"),
            ("src/Aml.Core/High/Part/P.cs", "using Aml.Core.Low;\nnamespace Aml.Core.High.Part;\npublic class P { L? l; }"),
        ];
        var order = "Low\nLow.Child\nHigh\nHigh.Part\n" + (forbid ? "forbid High Low\n" : "");
        string[] orderOnly = ["AML0003 src/Aml.Core/Low/L.cs:2: src/Aml.Core/Low/L.cs: Aml.Core.Low may not use Aml.Core.Low.Child: Aml.Core.Low.Child.K"];
        string[] covered =
        [
            "AML0003 src/Aml.Core/High/H.cs:1: src/Aml.Core/High/H.cs: Aml.Core.High may not use Aml.Core.Low.Child: using Aml.Core.Low.Child;",
            "AML0003 src/Aml.Core/High/Part/P.cs:1: src/Aml.Core/High/Part/P.cs: Aml.Core.High.Part may not use Aml.Core.Low: using Aml.Core.Low;",
        ];

        Assert.Equal(forbid ? [.. covered, .. orderOnly] : orderOnly,
            await AnalyzerRun.Diagnostics(new CoreNamespaceOrderAnalyzer(), "src/Aml.Core/", sources, [(Rules, order)]));
    }

    [Fact]
    public async Task A_forbid_row_does_not_cover_a_namespace_whose_name_only_starts_with_a_side() =>
        Assert.Equal(["AML0003 src/Aml.Core/High/H.cs:1: src/Aml.Core/High/H.cs: Aml.Core.High may not use Aml.Core.Low: using Aml.Core.Low;"],
            await AnalyzerRun.Diagnostics(new CoreNamespaceOrderAnalyzer(), "src/Aml.Core/",
                [
                    ("src/Aml.Core/Low/L.cs", "namespace Aml.Core.Low;\npublic class L { }"),
                    ("src/Aml.Core/LowX/X.cs", "namespace Aml.Core.LowX;\npublic class X { }"),
                    ("src/Aml.Core/High/H.cs", "using Aml.Core.Low;\nusing Aml.Core.LowX;\nnamespace Aml.Core.High;\npublic class H { L? l; X? x; }"),
                    ("src/Aml.Core/HighX/Y.cs", "using Aml.Core.Low;\nnamespace Aml.Core.HighX;\npublic class Y { L? l; }"),
                ],
                [(Rules, "Low\nLowX\nHigh\nHighX\nforbid High Low\n")]));

    // Exact: a later namespace's child is its own row, so it may be used where that child is listed before the user.
    [Fact]
    public async Task An_order_row_refuses_a_later_namespace_but_not_its_child_listed_earlier() =>
        Assert.Equal(["AML0003 src/Aml.Core/High/H.cs:2: src/Aml.Core/High/H.cs: Aml.Core.High may not use Aml.Core.Mid: using Aml.Core.Mid;"],
            await AnalyzerRun.Diagnostics(new CoreNamespaceOrderAnalyzer(), "src/Aml.Core/",
                [
                    ("src/Aml.Core/Mid/Child/C.cs", "namespace Aml.Core.Mid.Child;\npublic class C { }"),
                    ("src/Aml.Core/High/H.cs", "using Aml.Core.Mid.Child;\nusing Aml.Core.Mid;\nnamespace Aml.Core.High;\npublic class H { C? c; M? m; }"),
                    ("src/Aml.Core/Mid/M.cs", "namespace Aml.Core.Mid;\npublic class M { }"),
                ],
                [(Rules, "Mid.Child\nHigh\nMid\n")]));

    [Fact]
    public async Task An_allow_row_holds_one_text_in_one_file()
    {
        var with = await AnalyzerRun.Diagnostics(new CoreNamespaceOrderAnalyzer(), "src/Aml.Core/", Sources, [(Rules, Order + Allow)]);
        var without = await AnalyzerRun.Diagnostics(new CoreNamespaceOrderAnalyzer(), "src/Aml.Core/", Sources, [(Rules, Order)]);

        Assert.Equal(["AML0003 src/Aml.Core/Shared/A.cs:5: src/Aml.Core/Shared/A.cs: Aml.Core.Shared may not use Aml.Core.Normalization: Normalization.Add"],
            without.Except(with));
    }
}

using Aml.Analyzers;

namespace Aml.Tests.Unit.Architecture;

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
    public async Task An_allow_row_holds_one_text_in_one_file()
    {
        var with = await AnalyzerRun.Diagnostics(new CoreNamespaceOrderAnalyzer(), "src/Aml.Core/", Sources, [(Rules, Order + Allow)]);
        var without = await AnalyzerRun.Diagnostics(new CoreNamespaceOrderAnalyzer(), "src/Aml.Core/", Sources, [(Rules, Order)]);

        Assert.Equal(["AML0003 src/Aml.Core/Shared/A.cs:5: src/Aml.Core/Shared/A.cs: Aml.Core.Shared may not use Aml.Core.Normalization: Normalization.Add"],
            without.Except(with));
    }
}

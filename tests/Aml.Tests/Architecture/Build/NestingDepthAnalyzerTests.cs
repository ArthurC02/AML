using Aml.Analyzers;

namespace Aml.Tests.Architecture.Build;

[Architecture(typeof(NestingDepthAnalyzer))]
public class NestingDepthAnalyzerTests
{
    private const string Rules = "build/Aml.Analyzers/Rules/nesting-depth.txt";

    [Theory]
    [InlineData("var x = 1; x++; return;", 0)]
    [InlineData("for (var i = 0; i < 3; i++) { if (i > 1) { } }", 2)]
    [InlineData("if (a) { for (;;) { if (b) break; } }", 3)]
    [InlineData("if (a) { } else if (b) { } else if (c) { } else { }", 1)]
    [InlineData("if (a) { } else if (b) { if (c) { } } else { while (d) { } }", 2)]
    [InlineData("foreach (var x in xs) if (x) y();", 2)]
    [InlineData("foreach (var x in xs) foreach (var y in x) if (y) z(); else w();", 3)]
    [InlineData("foreach (var x in xs) { xs.ForEach(y => { foreach (var z in y) { } }); }", 2)]
    [InlineData("var f = (int y) => { if (y > 0) { } }; F(delegate { while (b) { } });", 1)]
    [InlineData("if (a) { int F(int x) { if (x > 0) { return 1; } return 0; } }", 2)]
    [InlineData("switch (x) { case 1: if (y) { } break; case { A: 2 }: default: break; }", 2)]
    [InlineData("try { } catch (E e) when (f) { if (a) { } } finally { }", 2)]
    [InlineData("do { if (a) { } } while (b);", 2)]
    [InlineData("using (var s = Open()) { lock (o) { } }", 2)]
    [InlineData("using var s = Open(); if (a) { }", 1)]
    [InlineData("var y = x switch { 1 => a ? b : c, _ => new Y { Z = 0 } }; var q = from v in vs where v select v;", 0)]
    [InlineData("if (a) { var s = \"if (b) { for (;;) { } }\"; }", 1)]
    [InlineData("if (a) { /* if (b) { while (c) { } } */ // for (;;) { if (d) { } }\n }", 1)]
    public void The_measure_counts_control_statement_nesting(string body, int expected) =>
        Assert.Equal(expected, Assert.Single(NestingDepth.Measure($"class C {{ void M() {{ {body} }} }}")).Depth);

    [Fact]
    public void The_measure_names_each_member_with_a_body()
    {
        const string source = """
            namespace N;
            public sealed class C(int a)
            {
                private static readonly Func<int, int> Field = x => { if (x > 0) { if (x > 1) { } } return x; };
                public int Property { get { foreach (var y in Ys) { } return 0; } set => Set(value); }
                public int Arrow => a;
                public C() : this(0) { }
                private static void F<T>() where T : class { while (true) { } }
                private static (bool A, int B) Pair(int x) { if (x > 0) { } return (true, x); }
                private Task<(string? U, int V)> G() => Run(() => { lock (this) { } });
                public static bool operator ==(C x, C y) { if (x.a > 0) { } return true; }
                public static bool operator <(C x, C y) { while (x.a < y.a) { } return true; }
            }
            """;
        Assert.Equal(
            [
                ("Field", 4, 2), ("Property.get", 5, 1), ("Property.set", 5, 0), ("Arrow", 6, 0), ("C", 7, 0), ("F", 8, 1), ("Pair", 9, 1), ("G", 10, 1),
                ("operator", 11, 1), ("operator", 12, 1),
            ],
            NestingDepth.Measure(source).Select(m => (m.Name, m.Line, m.Depth)));
    }

    [Fact]
    public async Task A_file_holds_its_row_exactly()
    {
        const string deep = "class D\n{\n    void M() { if (a) { for (;;) { if (b) { } } } }\n}";
        (string, string)[] sources =
        [
            ("src/Aml.Core/Shared/Deep.cs", deep),
            ("src/Aml.Core/Shared/Lowered.cs", "class L { void M() { if (a) { } } }"),
            ("src/Aml.Core/Shared/Held.cs", deep),
        ];
        const string rows = "limit 2\nsrc/Aml.Core/Shared/Lowered.cs 1 0\nsrc/Aml.Core/Shared/Held.cs 1 0\nsrc/Aml.Core/Shared/Gone.cs 1 0\nsrc/Aml.Gone/X.cs 1 0\n";

        Assert.Equal(
            [
                $"AML0010 {Rules}:2: src/Aml.Core/Shared/Lowered.cs: 0 methods at 3 and 0 deeper, fewer than the row's 1 and 0: lower its row",
                $"AML0010 {Rules}:4: src/Aml.Core/Shared/Gone.cs: no such file: remove its row",
                $"AML0010 {Rules}:5: src/Aml.Gone/X.cs: no such file: remove its row",
                "AML0010 src/Aml.Core/Shared/Deep.cs:3: src/Aml.Core/Shared/Deep.cs: M nests 3 deep; the file has 1 methods at 3 and 0 deeper, its row allows 0 and 0",
            ],
            await AnalyzerRun.Diagnostics(new NestingDepthAnalyzer(), "src/Aml.Core/", sources,
                [(Rules, rows), ("src/Aml.Core/Aml.Core.csproj", "<Project />")]));
    }
}

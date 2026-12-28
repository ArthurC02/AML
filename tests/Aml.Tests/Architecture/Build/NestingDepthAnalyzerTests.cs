using Aml.Analyzers;

namespace Aml.Tests.Architecture.Build;

[Architecture(typeof(NestingDepthAnalyzer))]
public class NestingDepthAnalyzerTests
{
    [Theory]
    [InlineData("void M() { for (;;) { if (a) { } } }", "if")]
    [InlineData("void M() { if (a) { } else if (b) { } else { } }", null)]
    [InlineData("void M() { if (a) { } else if (b) { if (c) { } } }", "if")]
    [InlineData("void M() { if (a) { } else { while (d) { } } }", "while")]
    [InlineData("void M() { foreach (var x in xs) foreach (var y in x) z(); }", "foreach")]
    [InlineData("void M() { foreach (var (x, y) in xs) { if (x) { } } }", "if")]
    [InlineData("void M() { if (a) { foreach (var (x, y) in xs) { } } }", "foreach")]
    [InlineData("void M() { foreach (var x in xs) { xs.ForEach(y => { foreach (var z in y) { } }); } }", "foreach")]
    [InlineData("void M() { F(delegate { while (b) { } }); if (a) { } }", null)]
    [InlineData("void M() { if (a) { int F(int x) { if (x > 0) { return 1; } return 0; } } }", "if")]
    [InlineData("void M() { switch (x) { case 1: do { } while (b); break; } }", "do")]
    [InlineData("void M() { if (a) { switch (x) { default: break; } } }", "switch")]
    [InlineData("void M() { try { while (b) { } } catch (E e) when (f) { if (a) { } } finally { } }", null)]
    [InlineData("void M() { if (a) { try { } finally { } } }", null)]
    [InlineData("void M() { if (a) { try { while (b) { } } finally { } } }", "while")]
    [InlineData("void M() { using (var s = Open()) { lock (o) { } } }", "lock")]
    [InlineData("void M() { if (a) { using (var s = Open()) { } } }", "using")]
    [InlineData("void M() { using (Open()) using (Open()) { } }", null)]
    [InlineData("void M() { using var s = Open(); if (a) { } }", null)]
    [InlineData("void M() { if (a) { var y = x switch { 1 => a ? b : c, _ => 0 }; } }", null)]
    [InlineData("System.Action F = () => { if (a) { if (b) { } } };", "if")]
    [InlineData("int P { get { while (a) { if (b) { } } return 0; } }", "if")]
    [InlineData("public static implicit operator bool(C x) { if (a) { if (b) { } } return true; }", "if")]
    public async Task A_control_statement_inside_another_is_an_error(string member, string? nested) =>
        Assert.Equal(nested is null ? [] : [$"AML0010 src/Aml.Core/Shared/A.cs:3: {nested} stands inside another control statement: one level is the limit"],
            await AnalyzerRun.Diagnostics(new NestingDepthAnalyzer(), "src/Aml.Core/", [("src/Aml.Core/Shared/A.cs", $"class C\n{{\n{member}\n}}")], []));
}

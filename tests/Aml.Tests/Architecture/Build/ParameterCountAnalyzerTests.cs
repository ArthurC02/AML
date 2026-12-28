using Aml.Analyzers;

namespace Aml.Tests.Architecture.Build;

[Architecture(typeof(ParameterCountAnalyzer))]
public class ParameterCountAnalyzerTests
{
    private const string Four = "(int a, int b, int c, int d)";
    private const string Logged = "[Microsoft.Extensions.Logging.LoggerMessage] ";
    private const string LoggedType = "namespace Microsoft.Extensions.Logging { class LoggerMessageAttribute : System.Attribute { } }";
    private const string Suppress = "[System.Diagnostics.CodeAnalysis." + BuildSwitchesAnalyzer.SuppressionName + "(\"Design\", \"AML0023\", Justification = \"x\")] ";

    [Theory]
    [InlineData("class C { void M(int a, int b, int c) { } }", 0)]
    [InlineData("class C { void M(int a, int b, int c, System.Threading.CancellationToken d) { } }", 0)]
    [InlineData("class C { void M(int a, int b, int c, int d, System.Threading.CancellationToken e) { } }", 1)]
    [InlineData("class C { void M" + Four + " { } }", 1)]
    [InlineData("partial class C { private partial void M" + Four + "; [System.CodeDom.Compiler.GeneratedCode(\"g\", \"1\")] private partial void M" + Four + " { } }", 2)]
    [InlineData("class C { C" + Four + " { } }", 1)]
    [InlineData("class C" + Four + " { }", 1)]
    [InlineData("struct S" + Four + " { }", 1)]
    [InlineData("class C { void M() { void F" + Four + " { } } }", 1)]
    [InlineData("class C { object F = " + Four + " => a; }", 1)]
    [InlineData("class C { object F = delegate " + Four + " { }; }", 1)]
    [InlineData("delegate void D" + Four + ";", 1)]
    [InlineData("record R" + Four + ";", 0)]
    [InlineData("record struct R" + Four + ";", 0)]
    [InlineData("record R { void M" + Four + " { } }", 1)]
    [InlineData("abstract class B { public abstract void M" + Four + "; } class C : B { public override void M" + Four + " { } }", 1)]
    [InlineData("interface I { void M" + Four + "; } class C : I { public void M" + Four + " { } }", 1)]
    [InlineData("interface I { void M" + Four + "; } class C : I { void I.M" + Four + " { } }", 1)]
    [InlineData("interface I { void M(); } class C : I { public void M() { } public void M" + Four + " { } }", 1)]
    [InlineData("class C { int this[int a, int b, int c, int d] => a; }", 1)]
    [InlineData("class C { int this[int a, int b, int c] => a; }", 0)]
    [InlineData("interface I { int this[int a, int b, int c, int d] { get; } } class C : I { public int this[int a, int b, int c, int d] => a; }", 1)]
    [InlineData("partial class C { " + Logged + "private partial void M" + Four + "; [System.CodeDom.Compiler.GeneratedCode(\"g\", \"1\")] private partial void M" + Four + " { } } " + LoggedType, 0)]
    [InlineData("class C { [System.Runtime.InteropServices.DllImport(\"x\")] static extern void M" + Four + "; }", 0)]
    [InlineData("partial class C { [System.Runtime.InteropServices.LibraryImport(\"x\")] private static partial void M" + Four + "; private static partial void M" + Four + " { } }", 0)]
    [InlineData("class LoggerMessageAttribute : System.Attribute { } class C { [LoggerMessage] void M" + Four + " { } }", 1)]
    [InlineData("class C { " + Suppress + "void M" + Four + " { } }", 0)]
    public async Task More_than_three_parameters_are_an_error_where_they_are_chosen(string source, int found) =>
        Assert.Equal(Enumerable.Repeat("AML0023 src/Aml.Core/Shared/A.cs:1: 4 parameters: 3 is the limit, a CancellationToken not counted", found),
            await AnalyzerRun.Diagnostics(new ParameterCountAnalyzer(), "src/Aml.Core/", [("src/Aml.Core/Shared/A.cs", source)], []));
}

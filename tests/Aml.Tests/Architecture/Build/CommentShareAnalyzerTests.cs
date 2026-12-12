using System.Diagnostics.CodeAnalysis;
using Aml.Analyzers;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Diagnostics;

namespace Aml.Tests.Architecture.Build;

[Architecture(typeof(CommentShareAnalyzer))]
public class CommentShareAnalyzerTests
{
    [Theory]
    [InlineData("\n   \n\t\n", 0, 0)]
    [InlineData("// a note\nclass C { }", 1, 1)]
    [InlineData("/// <summary>A type.</summary>\nclass C { }", 1, 1)]
    [InlineData("/* one\n   two\n   three */\nclass C { }", 1, 3)]
    [InlineData("/* one line */\nclass C { }", 1, 1)]
    [InlineData("/* a\n\n b */\nclass C { }", 1, 2)]
    [InlineData("class C { } // trailing", 1, 0)]
    [InlineData("class C { string s = \"// in a string\"; }", 1, 0)]
    [InlineData("class C\n{\n    string s = @\"\n// in a verbatim string\n\";\n}", 6, 0)]
    [InlineData("// one\n\n/// two\n/* three */", 0, 3)]
    public void A_line_is_code_comment_or_neither(string source, int code, int comment)
    {
        var ct = TestContext.Current.CancellationToken;
        Assert.Equal((code, comment), CommentShare.Count(CSharpSyntaxTree.ParseText(source, cancellationToken: ct), ct));
    }

    // 1 comment line beside 9 code lines is exactly 10% and passes; beside 8 it is 11.1% and is reported.
    [Theory]
    [InlineData(9, null, "Sample.cs", false)]
    [InlineData(8, null, "Sample.cs", true)]
    [InlineData(8, "20", "Sample.cs", false)]
    [InlineData(8, null, "/home/bin/obj/repo/src/Sample/Sample.cs", true)]
    [InlineData(8, null, "Sample.g.cs", false)]
    public async Task The_share_is_reported_only_above_the_limit(int codeLines, string? limit, string path, bool reported)
    {
        var source = "// one comment\n" + string.Concat(Enumerable.Range(0, codeLines).Select(i => $"class C{i} {{ }}\n"));
        var ct = TestContext.Current.CancellationToken;
        var compilation = CSharpCompilation.Create("Sample", [CSharpSyntaxTree.ParseText(source, path: path, cancellationToken: ct)]);
        var options = new AnalyzerOptions([], new Options(limit));

        var diagnostics = await compilation.WithAnalyzers([new CommentShareAnalyzer()], options).GetAnalyzerDiagnosticsAsync(ct);

        if (!reported) { Assert.Empty(diagnostics); return; }
        var d = Assert.Single(diagnostics);
        Assert.Equal(("AML0001", "Sample: 1 comment lines, 8 code lines, 11.1% comments, over the limit of 10%; most comment lines: Sample.cs (1)"),
            (d.Id, d.GetMessage(System.Globalization.CultureInfo.InvariantCulture)));
    }

    // A project cannot load itself as an analyzer, so the analyzer's own sources, given as additional files, are counted as a
    // project of their own at the default limit.
    [Theory]
    [InlineData(9, false)]
    [InlineData(8, true)]
    public async Task The_analyzer_project_keeps_the_limit_itself(int codeLines, bool reported)
    {
        var own = "// one comment\n" + string.Concat(Enumerable.Range(0, codeLines).Select(i => $"class C{i} {{ }}\n"));

        var diagnostics = await AnalyzerRun.Diagnostics(new CommentShareAnalyzer(), "tests/Aml.Tests/", [("tests/Aml.Tests/T.cs", "class T { }")],
            [("build/Aml.Analyzers/Own.cs", own), ("build/Aml.Analyzers/Rules/r.txt", "// x\n// y")]);

        Assert.Equal(reported
            ? ["AML0001 build/Aml.Analyzers/Own.cs:1: Aml.Analyzers: 1 comment lines, 8 code lines, 11.1% comments, over the limit of 10%; most comment lines: Own.cs (1)"]
            : [], diagnostics);
    }

    // A subset build of the test project compiles some of its sources only: their share is not judged, the analyzers' still is.
    [Theory]
    [InlineData(null, true)]
    [InlineData("true", false)]
    public async Task A_subset_build_judges_only_the_analyzers_share(string? subset, bool projectJudged)
    {
        var over = "// one comment\n" + string.Concat(Enumerable.Range(0, 8).Select(i => $"class C{i} {{ }}\n"));

        var diagnostics = await AnalyzerRun.Diagnostics(new CommentShareAnalyzer(), "tests/Aml.Tests/", [("tests/Aml.Tests/T.cs", over)],
            [("build/Aml.Analyzers/Own.cs", over)], subset: subset);

        string[] analyzers = ["AML0001 build/Aml.Analyzers/Own.cs:1: Aml.Analyzers: 1 comment lines, 8 code lines, 11.1% comments, over the limit of 10%; most comment lines: Own.cs (1)"];
        Assert.Equal(projectJudged
            ? [.. analyzers, "AML0001 tests/Aml.Tests/T.cs:1: Sample: 1 comment lines, 8 code lines, 11.1% comments, over the limit of 10%; most comment lines: T.cs (1)"]
            : analyzers, diagnostics);
    }

    private sealed class Options(string? limit) : AnalyzerConfigOptionsProvider
    {
        private readonly Values _values = new(limit);
        public override AnalyzerConfigOptions GlobalOptions => _values;
        public override AnalyzerConfigOptions GetOptions(SyntaxTree tree) => _values;
        public override AnalyzerConfigOptions GetOptions(AdditionalText textFile) => _values;
    }

    private sealed class Values(string? limit) : AnalyzerConfigOptions
    {
        public override bool TryGetValue(string key, [NotNullWhen(true)] out string? value)
        {
            value = key == CommentShareAnalyzer.LimitKey ? limit : null;
            return value is not null;
        }
    }
}

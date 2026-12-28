using Aml.Analyzers;

namespace Aml.Tests.Architecture.Build;

[Architecture(typeof(NoCommentsAnalyzer))]
public class NoCommentsAnalyzerTests
{
    private const string Message = "a comment: say it in a name or in docs/";

    [Theory]
    [InlineData("class C { }\n// a note", 2)]
    [InlineData("class C { } // trailing", 1)]
    [InlineData("/// <summary>A type.</summary>\nclass C { }", 1)]
    [InlineData("class C { /* inside */ }", 1)]
    [InlineData("#pragma warning disable CS0168 // why\nclass C { }", 1)]
    [InlineData("class C { string s = \"// in a string\"; }", null)]
    [InlineData("class C { string s = @\"\n/* in a verbatim string */\"; }", null)]
    public async Task Every_comment_is_an_error(string source, int? line) =>
        Assert.Equal(line is null ? [] : [$"AML0001 src/Aml.Api/T.cs:{line}: {Message}"],
            await AnalyzerRun.Diagnostics(new NoCommentsAnalyzer(), "src/Aml.Api/", [("src/Aml.Api/T.cs", source), ("src/Aml.Api/obj/G.cs", "// generated")], []));

    [Theory]
    [InlineData("#pragma warning disable AML0023\nclass C { }", 1)]
    [InlineData("class C { }\n#pragma warning disable CA1031, S104", 2)]
    [InlineData("#pragma warning disable S138\nclass C { }", 1)]
    [InlineData("#pragma warning disable\nclass C { }", 1)]
    [InlineData("#pragma warning disable CA1031\nclass C { }\n#pragma warning restore CA1031", null)]
    [InlineData("#pragma warning restore AML0023\nclass C { }", null)]
    public async Task A_pragma_that_silences_a_rule_of_ours_is_an_error(string source, int? line) =>
        Assert.Equal(line is null ? [] : [$"AML0001 src/Aml.Api/T.cs:{line}: a pragma silences a rule of ours: give the place a suppression attribute with its reason"],
            await AnalyzerRun.Diagnostics(new NoCommentsAnalyzer(), "src/Aml.Api/", [("src/Aml.Api/T.cs", source)], []));

    [Fact]
    public async Task The_analyzers_own_sources_are_read_as_files() =>
        Assert.Equal([$"AML0001 build/Aml.Analyzers/Own.cs:2: {Message}"],
            await AnalyzerRun.Diagnostics(new NoCommentsAnalyzer(), "tests/Aml.Tests/", [("tests/Aml.Tests/T.cs", "class T { }")],
                [("build/Aml.Analyzers/Own.cs", "class C { }\n// one"), ("build/Aml.Analyzers/Rules/r.txt", "// x")]));
}

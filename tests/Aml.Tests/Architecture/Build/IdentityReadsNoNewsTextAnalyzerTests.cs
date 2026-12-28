using Aml.Analyzers;

namespace Aml.Tests.Architecture.Build;

[Architecture(typeof(IdentityReadsNoNewsTextAnalyzer))]
public class IdentityReadsNoNewsTextAnalyzerTests
{
    private const string Rules = "build/Aml.Analyzers/Rules/identity-reads-no-news-text.txt";
    private const string Data = """
        folder src/Aml.Core/Identity
        adapter src/Aml.Core/Identity/PairTexts.cs
        allow Notes.cs: return part.Text;
        allow Notes.cs: var gone = x.Text;
        """;

    private static readonly (string, string)[] Sources =
    [
        ("src/Aml.Core/Identity/PairTexts.cs", "class P { object R(N n) => NewsStated.Read(n.Text); }"),
        ("src/Aml.Core/Identity/Notes.cs", "class Notes\n{\n    string A(Part part) { return part.Text; }\n    string B(Item i) => i.Text;\n    object C(N n) => NewsIdentifiers.Read(n);\n    object D(string s) => IdentifierItem.Kind(s);\n    object E(string s) => (UnreadAges.A, SearchedNameForms.B, SentenceAges.C, StatedAgeForms.D, SearchedName.E,WholeMentions.F, StatedAgeWording.G, ImplausibleAgeAtDatedDocument.H, ImplausibleAgeWords.I);\n}"),
        ("src/Aml.Core/Identity/Pattern.cs", "class Pattern { bool M(object o) => o is Item { Text: \"\" }; string S = \".Text\"; }"),
        ("src/Aml.Core/Cases/Other.cs", "class Other { string M(Item i) => i.Text; }"),
    ];

    [Fact]
    public async Task Outside_the_adapter_no_identity_file_reads_a_text_but_on_an_allowed_line() =>
        Assert.Equal(
            [
                $"AML0014 {Rules}:4: allowed line no longer found: allow Notes.cs: var gone = x.Text;",
                "AML0014 src/Aml.Core/Identity/Notes.cs:4: src/Aml.Core/Identity/Notes.cs: .Text in string B(Item i) => i.Text;",
                "AML0014 src/Aml.Core/Identity/Notes.cs:5: src/Aml.Core/Identity/Notes.cs: NewsIdentifiers.Read(",
                "AML0014 src/Aml.Core/Identity/Notes.cs:6: src/Aml.Core/Identity/Notes.cs: IdentifierItem",
                "AML0014 src/Aml.Core/Identity/Notes.cs:7: src/Aml.Core/Identity/Notes.cs: ImplausibleAgeAtDatedDocument",
                "AML0014 src/Aml.Core/Identity/Notes.cs:7: src/Aml.Core/Identity/Notes.cs: ImplausibleAgeWords",
                "AML0014 src/Aml.Core/Identity/Notes.cs:7: src/Aml.Core/Identity/Notes.cs: SearchedName",
                "AML0014 src/Aml.Core/Identity/Notes.cs:7: src/Aml.Core/Identity/Notes.cs: SearchedNameForms",
                "AML0014 src/Aml.Core/Identity/Notes.cs:7: src/Aml.Core/Identity/Notes.cs: SentenceAges",
                "AML0014 src/Aml.Core/Identity/Notes.cs:7: src/Aml.Core/Identity/Notes.cs: StatedAgeForms",
                "AML0014 src/Aml.Core/Identity/Notes.cs:7: src/Aml.Core/Identity/Notes.cs: StatedAgeWording",
                "AML0014 src/Aml.Core/Identity/Notes.cs:7: src/Aml.Core/Identity/Notes.cs: UnreadAges",
                "AML0014 src/Aml.Core/Identity/Notes.cs:7: src/Aml.Core/Identity/Notes.cs: WholeMentions",
                "AML0014 src/Aml.Core/Identity/Pattern.cs:1: src/Aml.Core/Identity/Pattern.cs: Text: in class Pattern { bool M(object o) => o is Item { Text: \"\" }; string S = \".Text\"; }",
            ],
            await AnalyzerRun.Diagnostics(new IdentityReadsNoNewsTextAnalyzer(), "src/Aml.Core/", Sources, [(Rules, Data)]));

    [Theory]
    [InlineData("StatedAgeForms.Stated(m, false)", "StatedAgeForms")]
    [InlineData("StatedAgeForms.Plausible(m.Value)", "StatedAgeForms")]
    [InlineData("new NameAges(true).Ages", "NameAges")]
    [InlineData("NumberChains.Of(m.Value, [])", "NumberChains")]
    [InlineData("StatedAges.Read(m.Value, [])", "StatedAges.Read(")]
    [InlineData("StatedAges.FindStatedAge(m.Value, [])", "StatedAges.FindStatedAge(")]
    public async Task No_identity_file_reads_an_age_itself(string call, string named) =>
        Assert.Equal(
            [$"AML0014 src/Aml.Core/Identity/Ages.cs:1: src/Aml.Core/Identity/Ages.cs: {named}"],
            await AnalyzerRun.Diagnostics(new IdentityReadsNoNewsTextAnalyzer(), "src/Aml.Core/",
                [("src/Aml.Core/Identity/PairTexts.cs", "class P;"), ("src/Aml.Core/Identity/Ages.cs", $"class Ages {{ object M(Match m) => {call}; }}")],
                [(Rules, "folder src/Aml.Core/Identity\nadapter src/Aml.Core/Identity/PairTexts.cs\n")]));
}

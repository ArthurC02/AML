using Aml.Analyzers;

namespace Aml.Tests.Architecture.Build;

[Architecture(typeof(TextCleaningAnalyzer))]
public class TextCleaningAnalyzerTests
{
    private static readonly HashSet<(string File, string Rule)> Allowed =
    [
        ("src/Aml.Core/SharedKernel/Normalization/ChineseNumerals.cs", "〇"),
        ("src/Aml.Infra/PublicTextReading/Onnx/BertWordPiece.cs", "ideograph range"),
        ("src/Aml.Core/SharedKernel/Normalization/Documents/DocumentNumbers.cs", "white-space split"),
    ];

    // Each forbidden form is found, and the same text in a comment or a string is not.
    [Theory]
    [InlineData("var n = s.Normalize(NormalizationForm.FormKC);", 1)]
    [InlineData("var n = s.Normalize( System.Text.NormalizationForm.FormD);", 1)]
    [InlineData("var c = (char)(x - 0xFEE0);", 1)]
    [InlineData("var c = x is >= 0xff10 and <= 0xFF19;", 2)]
    [InlineData("var h = r.Value is >= 0x3400 and <= 0x4DBF or >= 0x4E00 and <= 0x9FFF;", 4)]
    [InlineData("var h = r.Value is >= 0xF900 and <= 0xFAFF or >= 0x20000 and <= 0x323AF or <= 0x3FFFF;", 5)]
    [InlineData("var bad = cp == 0xFFFD;", 1)]
    [InlineData("var x = 0x34000 + 0x9FFFE;", 0)]
    [InlineData("var s = string.Concat(t.Where(c => !char.IsWhiteSpace(c)));", 1)]
    [InlineData("var s = string.Concat(t.Where(ch => ! char.IsWhiteSpace( ch )));", 1)]
    [InlineData("var s = t.Where(c => !char.IsWhiteSpace(c) && c != '-');", 0)]
    [InlineData("var w = t.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);", 1)]
    [InlineData("if (c == '○') return;", 1)]
    [InlineData("if (c is '！' or '？') return;", 2)]
    [InlineData("if (c == '\\u3000') return;", 1)]
    [InlineData("if (c == '\\u2028') return;", 1)]
    [InlineData("if (c == '\\x85') return;", 1)]
    [InlineData("if (c == '\\u00A0' || c == '\\uFFFD') return;", 2)]
    [InlineData("if (c is >= '\\u001C' and <= '\\u001f') return;", 2)]
    [InlineData("if (c is >= '\\u001B' and <= '\\u0020') return;", 0)]
    [InlineData("if (c is >= '㐀' and <= '鿿') return;", 2)]
    [InlineData("if (c == '〇') return;", 1)]
    [InlineData("// c == '○', 0x4E00, t.Where(c => !char.IsWhiteSpace(c)) and s.Normalize(NormalizationForm.FormKC) in a comment", 0)]
    [InlineData("var s = \"○ 0xFEE0 0x9FFF .Normalize(NormalizationForm.FormKC) Split((char[]?)null\";", 0)]
    [InlineData("if (c == '-' || c == '\\n') return;", 0)]
    [InlineData("var n = TextFolding.Nfkc(s);", 0)]
    public void The_scanner_finds_each_forbidden_form(string code, int expected) =>
        Assert.Equal(expected, TextCleaningAnalyzer.Violations("src/Sample.cs", code, Allowed).Count());

    [Theory]
    [InlineData("src/Aml.Core/SharedKernel/Normalization/ChineseNumerals.cs", "s.TrimStart('〇');", 0)]
    [InlineData("src/Sample.cs", "s.TrimStart('〇');", 1)]
    [InlineData("src/Aml.Infra/PublicTextReading/Onnx/BertWordPiece.cs", "var h = cp is >= 0x4E00 and <= 0x9FFF || cp == 0xFFFD;", 0)]
    [InlineData("src/Aml.Infra/PublicTextReading/Onnx/BertWordPiece.cs", "var n = s.Normalize(NormalizationForm.FormKC);", 1)]
    [InlineData("src/Aml.Core/SharedKernel/Normalization/Documents/DocumentNumbers.cs", "var w = t.Split((char[]?)null);", 0)]
    [InlineData("src/Aml.Core/SharedKernel/Normalization/Documents/DocumentNumbers.cs", "var c = (char)(x - 0xFEE0);", 1)]
    public void An_allowance_holds_only_in_its_file_and_for_its_rule(string path, string code, int expected) =>
        Assert.Equal(expected, TextCleaningAnalyzer.Violations(path, code, Allowed).Count());

    [Fact]
    public async Task The_module_files_are_not_read_and_an_allow_row_names_a_file_and_a_rule()
    {
        const string rules = "module src/Aml.Core/SharedKernel/TextCleaning/TextFolding.cs\nallow src/Aml.Core/SharedKernel/Normalization/Documents/DocumentNumbers.cs white-space split\n";
        const string split = "class C { string[] W(string t) => t.Split((char[]?)null); }";
        (string, string)[] sources =
        [
            ("src/Aml.Core/SharedKernel/TextCleaning/TextFolding.cs", split), ("src/Aml.Core/SharedKernel/Normalization/Documents/DocumentNumbers.cs", split), ("src/Aml.Core/Cases/C.cs", split),
        ];

        Assert.Equal(["AML0011 src/Aml.Core/Cases/C.cs:1: src/Aml.Core/Cases/C.cs: white-space split: .Split((char[]?)null"],
            await AnalyzerRun.Diagnostics(new TextCleaningAnalyzer(), "src/Aml.Core/", sources, [("build/Aml.Analyzers/Rules/text-cleaning.txt", rules)]));
    }
}

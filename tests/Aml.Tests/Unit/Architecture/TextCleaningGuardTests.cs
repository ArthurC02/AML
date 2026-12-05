using System.Globalization;
using System.Text.RegularExpressions;

namespace Aml.Tests.Unit.Architecture;

/// <summary>
/// Text cleaning has one home, Aml.Core/Shared/Text*.cs (extraction-and-normalization.md#text-cleaning). Production code
/// elsewhere under src/ calls it. This guard is an approximation, not a proof; exactly what it catches outside the module:
/// <list type="bullet">
/// <item>source (comments and literals masked): <c>.Normalize(NormalizationForm</c>; the hex numbers FEE0, FF01, FF10, FF19,
/// FF21, FF3A, FF41, FF5A, FF5E, 3000, 2028, 2029 (full width, ideographic space, line separators); the ideograph range ends
/// 3400, 4DBF, 4E00, 9FFF, F900, FAFF, 20000, 323AF, 3FFFF and FFFD; the white-space removal idiom
/// <c>.Where(c =&gt; !char.IsWhiteSpace(c))</c> with nothing else in the predicate; <c>Split((char[]?)null</c>;</item>
/// <item>char literals, written or escaped: the masks ○ 〇 ◯ ● ＊ Ｏ; NEL, LS, PS, zero-width space, ideographic space, no-break
/// space, the information separators U+001C..U+001F, U+FFFD; ０ ９ Ａ Ｚ ａ ｚ; ！ ？; · ‧ ・ ･; the range ends 㐀 and 鿿.</item>
/// </list>
/// Not caught: anything inside a string or a regex (character classes such as [○Ｏ] or [。！？]); 一 as a range end (it is also
/// the numeral one, which code may write); other spellings of the same idioms (string.Join over a Split, a Where with a second
/// condition, as NameComparison.IsName strips - / . beside white space); sets made of characters not listed above.
/// </summary>
public class TextCleaningGuardTests
{
    private static readonly string[] ModuleFiles =
        ["src/Aml.Core/Shared/TextCharacters.cs", "src/Aml.Core/Shared/TextFolding.cs", "src/Aml.Core/Shared/TextSpacing.cs"];

    private static readonly (string Rule, Regex Pattern)[] ForbiddenCode =
    [
        ("normalize", new(@"\.\s*Normalize\s*\(\s*(?:System\s*\.\s*Text\s*\.\s*)?NormalizationForm")),
        ("full-width", new(@"\b0x0*(?:FEE0|FF01|FF10|FF19|FF21|FF3A|FF41|FF5A|FF5E|3000|2028|2029)\b", RegexOptions.IgnoreCase)),
        ("ideograph range", new(@"\b0x0*(?:3400|4DBF|4E00|9FFF|F900|FAFF|20000|323AF|3FFFF|FFFD)\b", RegexOptions.IgnoreCase)),
        ("white-space removal", new(@"\.\s*Where\s*\(\s*(@?\w+)\s*=>\s*!\s*char\s*\.\s*IsWhiteSpace\s*\(\s*\1\s*\)\s*\)")),
        ("white-space split", new(@"\.\s*Split\s*\(\s*\(\s*char\s*\[\s*\]\s*\?\s*\)\s*null")),
    ];

    // Masks ○ 〇 ◯ ● ＊ Ｏ; NEL, LS, PS, zero-width space, ideographic space, no-break space, U+001C..U+001F, U+FFFD; the ends
    // of the full-width digits and letters ０ ９ Ａ Ｚ ａ ｚ; the sentence ends ！ ？; the name dots · ‧ ・ ･; the range ends 㐀 鿿.
    // Written as code points so no invisible character sits here.
    private static readonly HashSet<char> ForbiddenCharacters =
    [
        .. new[]
        {
            0x25CB, 0x3007, 0x25EF, 0x25CF, 0xFF0A, 0xFF2F, 0x0085, 0x2028, 0x2029, 0x200B, 0x3000, 0x00A0,
            0x001C, 0x001D, 0x001E, 0x001F, 0xFFFD,
            0xFF10, 0xFF19, 0xFF21, 0xFF3A, 0xFF41, 0xFF5A, 0xFF01, 0xFF1F, 0x00B7, 0x2027, 0x30FB, 0xFF65, 0x3400, 0x9FFF,
        }.Select(c => (char)c),
    ];

    // Each kept for its reason; a character rule is named by the character, a source rule by its name.
    private static readonly HashSet<(string File, string Rule)> Allowed =
    [
        ("src/Aml.Core/Normalization/ChineseNumerals.cs", "〇"),          // 〇 is the digit zero of a Chinese numeral
        ("src/Aml.Core/Retrieval/ProfileIndex.cs", "〇"),                 // the retrieval tiers read 〇 as punctuation, the numeral zero (臺北一〇一)
        ("src/Aml.Infra/Models/BertWordPiece.cs", "ideograph range"),         // the BERT tokenizer's own ranges and U+FFFD, as the models were trained
        ("src/Aml.Core/Normalization/DocumentNumbers.cs", "white-space split"), // counts the numbers a value holds: tokens, not cleaning
    ];

    [Fact]
    public void Production_code_cleans_text_only_through_the_module()
    {
        var repo = CoreDirectionTests.RepositoryRoot();
        var violations = new List<string>();
        foreach (var file in Directory.EnumerateFiles(Path.Combine(repo, "src"), "*.cs", SearchOption.AllDirectories))
        {
            var path = Path.GetRelativePath(repo, file).Replace(Path.DirectorySeparatorChar, '/');
            if (path.Contains("/obj/", StringComparison.Ordinal) || path.Contains("/bin/", StringComparison.Ordinal) || ModuleFiles.Contains(path)) continue;
            violations.AddRange(Violations(path, File.ReadAllText(file)));
        }
        Assert.True(violations.Count == 0, string.Join(Environment.NewLine, violations));
    }

    // The scanner itself: each forbidden form is found, and the same text in a comment or a string is not.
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
        Assert.Equal(expected, Violations("src/Sample.cs", code).Count());

    [Theory]
    [InlineData("src/Aml.Core/Normalization/ChineseNumerals.cs", "s.TrimStart('〇');", 0)]
    [InlineData("src/Sample.cs", "s.TrimStart('〇');", 1)]
    [InlineData("src/Aml.Infra/Models/BertWordPiece.cs", "var h = cp is >= 0x4E00 and <= 0x9FFF || cp == 0xFFFD;", 0)]
    [InlineData("src/Aml.Infra/Models/BertWordPiece.cs", "var n = s.Normalize(NormalizationForm.FormKC);", 1)]
    [InlineData("src/Aml.Core/Normalization/DocumentNumbers.cs", "var w = t.Split((char[]?)null);", 0)]
    [InlineData("src/Aml.Core/Normalization/DocumentNumbers.cs", "var c = (char)(x - 0xFEE0);", 1)]
    public void An_allowance_holds_only_in_its_file_and_for_its_rule(string path, string code, int expected) =>
        Assert.Equal(expected, Violations(path, code).Count());

    private static IEnumerable<string> Violations(string path, string text)
    {
        var code = CoreDirectionTests.MaskNonCode(text);
        foreach (var (rule, pattern) in ForbiddenCode)
            if (!Allowed.Contains((path, rule)))
                foreach (Match m in pattern.Matches(code))
                    yield return $"{path}:{Line(text, m.Index)}: {rule}: {m.Value}";
        foreach (Match m in CoreDirectionTests.NonCode.Matches(text))
            if (m.Value.StartsWith('\'') && Decode(m.Value[1..^1]) is { } c && ForbiddenCharacters.Contains(c) && !Allowed.Contains((path, c.ToString())))
                yield return $"{path}:{Line(text, m.Index)}: {m.Value} (U+{(int)c:X4})";
    }

    // The character of a char literal's body: one character, or an escape \uXXXX, \U0000XXXX or \x with one to four hex digits.
    private static char? Decode(string body) => body switch
    {
        [var c] => c,
        ['\\', 'u', .. var hex] when hex.Length == 4 => (char)int.Parse(hex, NumberStyles.HexNumber, CultureInfo.InvariantCulture),
        ['\\', 'U', .. var hex] when hex.Length == 8 => (char)int.Parse(hex, NumberStyles.HexNumber, CultureInfo.InvariantCulture),
        ['\\', 'x', .. var hex] when hex.Length is >= 1 and <= 4 => (char)int.Parse(hex, NumberStyles.HexNumber, CultureInfo.InvariantCulture),
        _ => null,
    };

    private static int Line(string text, int index) => 1 + text.AsSpan(0, index).Count('\n');
}

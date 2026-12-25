using System.Text;
using System.Text.RegularExpressions;
using Aml.Core.SharedKernel.TextCleaning;

namespace Aml.Tests.Unit.SharedKernel;

[Unit(typeof(TextFolding), typeof(TextCharacters), typeof(TextSpacing))]
public class TextCleaningTests
{
    private static readonly Dictionary<string, Func<Rune, bool>> Classes = new()
    {
        ["IsFullWidthDigit"] = r => r.IsBmp && TextCharacters.IsFullWidthDigit((char)r.Value),
        ["IsNoncharacter"] = TextCharacters.IsNoncharacter,
        ["IsDecimalDigit"] = TextCharacters.IsDecimalDigit,
        ["IsCjk"] = r => r.IsBmp && TextCharacters.IsCjk((char)r.Value),
        ["IsCjkUnified"] = r => r.IsBmp && TextCharacters.IsCjkUnified((char)r.Value),
        ["IsHanIdeograph"] = TextCharacters.IsHanIdeograph,
        ["IsCjkOrSupplementaryIdeograph"] = TextCharacters.IsCjkOrSupplementaryIdeograph,
        ["IsNameTermIdeograph"] = TextCharacters.IsNameTermIdeograph,
        ["IsWhiteSpaceOrInformationSeparator"] = r => r.IsBmp && TextCharacters.IsWhiteSpaceOrInformationSeparator((char)r.Value),
        ["IsNotesBlank"] = TextCharacters.IsNotesBlank,
        ["IsLineBreak"] = r => r.IsBmp && TextCharacters.IsLineBreak((char)r.Value),
        ["IsCjkSentenceEnd"] = r => r.IsBmp && TextCharacters.IsCjkSentenceEnd((char)r.Value),
        ["IsSentenceEnd"] = r => r.IsBmp && TextCharacters.IsSentenceEnd((char)r.Value),
        ["IsSentenceOrLineEnd"] = r => r.IsBmp && TextCharacters.IsSentenceOrLineEnd((char)r.Value),
        ["IsMaskSymbol"] = r => r.IsBmp && TextCharacters.IsMaskSymbol((char)r.Value),
        ["IsMaskedFormMask"] = r => r.IsBmp && TextCharacters.IsMaskedFormMask((char)r.Value),
        ["IsHiddenNameMask"] = r => r.IsBmp && TextCharacters.IsHiddenNameMask((char)r.Value),
        ["IsLetterMask"] = r => r.IsBmp && TextCharacters.IsLetterMask((char)r.Value),
        ["IsUnrenderable"] = TextCharacters.IsUnrenderable,
        ["IsNameSeparator"] = r => r.IsBmp && TextCharacters.IsNameSeparator((char)r.Value),
    };

    [Theory]
    [InlineData("IsFullWidthDigit", 0xFF0F, false)]
    [InlineData("IsFullWidthDigit", 0xFF10, true)]
    [InlineData("IsFullWidthDigit", 0xFF19, true)]
    [InlineData("IsFullWidthDigit", 0xFF1A, false)]
    [InlineData("IsNoncharacter", 0xFDCF, false)]
    [InlineData("IsNoncharacter", 0xFDD0, true)]
    [InlineData("IsNoncharacter", 0xFDEF, true)]
    [InlineData("IsNoncharacter", 0xFDF0, false)]
    [InlineData("IsNoncharacter", 0xFFFD, false)]
    [InlineData("IsNoncharacter", 0xFFFE, true)]
    [InlineData("IsNoncharacter", 0xFFFF, true)]
    [InlineData("IsNoncharacter", 0x10FFFF, true)]
    [InlineData("IsNoncharacter", 0x20000, false)]
    [InlineData("IsDecimalDigit", 0x1D7DD, true)]
    [InlineData("IsDecimalDigit", 0x3007, false)]
    public void Digits(string member, int codePoint, bool expected) => Assert.Equal(expected, Classes[member](new Rune(codePoint)));

    [Theory]
    [InlineData("3{0665}", 0, 1, true)]
    [InlineData("{0665}3", 1, 1, true)]
    [InlineData("3{1D7DD}", 0, 1, true)]
    [InlineData("{1D7DD}3", 2, 1, true)]
    [InlineData("a3b", 1, 1, false)]
    [InlineData("3, 5", 0, 1, false)]
    [InlineData("3", 0, 1, false)]
    public void Touching_a_decimal_digit(string text, int index, int length, bool expected) =>
        Assert.Equal(expected, TextCharacters.TouchesDecimalDigit(Chars(text), index, length));

    [Theory]
    [InlineData("IsCjk", 0x33FF, false)]
    [InlineData("IsCjk", 0x3400, true)]
    [InlineData("IsCjk", 0x9FFF, true)]
    [InlineData("IsCjk", 0xA000, false)]
    [InlineData("IsCjkUnified", 0x4DFF, false)]
    [InlineData("IsCjkUnified", 0x4E00, true)]
    [InlineData("IsCjkUnified", 0x9FFF, true)]
    [InlineData("IsCjkUnified", 0xA000, false)]
    [InlineData("IsHanIdeograph", 0x33FF, false)]
    [InlineData("IsHanIdeograph", 0x3400, true)]
    [InlineData("IsHanIdeograph", 0x4DBF, true)]
    [InlineData("IsHanIdeograph", 0x4DC0, false)]
    [InlineData("IsHanIdeograph", 0x4DFF, false)]
    [InlineData("IsHanIdeograph", 0x4E00, true)]
    [InlineData("IsHanIdeograph", 0x9FFF, true)]
    [InlineData("IsHanIdeograph", 0xA000, false)]
    [InlineData("IsHanIdeograph", 0xF8FF, false)]
    [InlineData("IsHanIdeograph", 0xF900, true)]
    [InlineData("IsHanIdeograph", 0xFAFF, true)]
    [InlineData("IsHanIdeograph", 0xFB00, false)]
    [InlineData("IsHanIdeograph", 0x1FFFF, false)]
    [InlineData("IsHanIdeograph", 0x20000, true)]
    [InlineData("IsHanIdeograph", 0x3FFFF, true)]
    [InlineData("IsHanIdeograph", 0x40000, false)]
    [InlineData("IsCjkOrSupplementaryIdeograph", 0x4DC0, true)]
    [InlineData("IsCjkOrSupplementaryIdeograph", 0xF900, false)]
    [InlineData("IsCjkOrSupplementaryIdeograph", 0x1FFFF, false)]
    [InlineData("IsCjkOrSupplementaryIdeograph", 0x20000, true)]
    [InlineData("IsCjkOrSupplementaryIdeograph", 0x3FFFF, true)]
    [InlineData("IsCjkOrSupplementaryIdeograph", 0x40000, false)]
    [InlineData("IsNameTermIdeograph", 0x33FF, false)]
    [InlineData("IsNameTermIdeograph", 0x3400, true)]
    [InlineData("IsNameTermIdeograph", 0x9FFF, true)]
    [InlineData("IsNameTermIdeograph", 0xA000, false)]
    [InlineData("IsNameTermIdeograph", 0xD7FF, false)]
    [InlineData("IsNameTermIdeograph", 0xE000, true)]
    [InlineData("IsNameTermIdeograph", 0xFAFF, true)]
    [InlineData("IsNameTermIdeograph", 0xFB00, false)]
    [InlineData("IsNameTermIdeograph", 0x1FFFF, false)]
    [InlineData("IsNameTermIdeograph", 0x20000, true)]
    [InlineData("IsNameTermIdeograph", 0x323AF, true)]
    [InlineData("IsNameTermIdeograph", 0x323B0, false)]
    public void Ideographs(string member, int codePoint, bool expected) => Assert.Equal(expected, Classes[member](new Rune(codePoint)));

    [Theory]
    [InlineData("IsWhiteSpaceOrInformationSeparator", 0x001B, false)]
    [InlineData("IsWhiteSpaceOrInformationSeparator", 0x001C, true)]
    [InlineData("IsWhiteSpaceOrInformationSeparator", 0x001F, true)]
    [InlineData("IsWhiteSpaceOrInformationSeparator", 0x3000, true)]
    [InlineData("IsNotesBlank", 0x007F, true)]
    [InlineData("IsNotesBlank", 0x3000, true)]
    [InlineData("IsNotesBlank", 0x200B, false)]
    public void White_space(string member, int codePoint, bool expected) => Assert.Equal(expected, Classes[member](new Rune(codePoint)));

    [Theory]
    [InlineData("IsLineBreak", 0x0009, false)]
    [InlineData("IsLineBreak", 0x000A, true)]
    [InlineData("IsLineBreak", 0x000B, true)]
    [InlineData("IsLineBreak", 0x000C, true)]
    [InlineData("IsLineBreak", 0x000D, true)]
    [InlineData("IsLineBreak", 0x000E, false)]
    [InlineData("IsLineBreak", 0x0085, true)]
    [InlineData("IsLineBreak", 0x2028, true)]
    [InlineData("IsLineBreak", 0x2029, true)]
    [InlineData("IsCjkSentenceEnd", 0x3002, true)]
    [InlineData("IsCjkSentenceEnd", 0xFF01, true)]
    [InlineData("IsCjkSentenceEnd", 0xFF1F, true)]
    [InlineData("IsCjkSentenceEnd", 0xFF1B, true)]
    [InlineData("IsCjkSentenceEnd", '!', false)]
    [InlineData("IsCjkSentenceEnd", 0xFF0C, false)]
    [InlineData("IsSentenceEnd", 0x3002, true)]
    [InlineData("IsSentenceEnd", '!', true)]
    [InlineData("IsSentenceEnd", '?', true)]
    [InlineData("IsSentenceEnd", ';', true)]
    [InlineData("IsSentenceEnd", '.', false)]
    [InlineData("IsSentenceEnd", '\n', false)]
    [InlineData("IsSentenceOrLineEnd", '\n', true)]
    [InlineData("IsSentenceOrLineEnd", ';', true)]
    [InlineData("IsSentenceOrLineEnd", '\r', false)]
    public void Line_and_sentence_ends(string member, int codePoint, bool expected) => Assert.Equal(expected, Classes[member](new Rune(codePoint)));

    [Theory]
    [InlineData("IsMaskSymbol", 0x25CB, true)]
    [InlineData("IsMaskSymbol", 0x3007, true)]
    [InlineData("IsMaskSymbol", 0x25EF, true)]
    [InlineData("IsMaskSymbol", 0x25CF, true)]
    [InlineData("IsMaskSymbol", 0x00D7, true)]
    [InlineData("IsMaskSymbol", 'O', false)]
    [InlineData("IsMaskedFormMask", 0x25CB, true)]
    [InlineData("IsMaskedFormMask", 0xFF2F, true)]
    [InlineData("IsMaskedFormMask", 'O', true)]
    [InlineData("IsMaskedFormMask", 'o', false)]
    [InlineData("IsMaskedFormMask", 0xFF0A, false)]
    [InlineData("IsHiddenNameMask", 'O', true)]
    [InlineData("IsHiddenNameMask", 0xFF0A, true)]
    [InlineData("IsHiddenNameMask", '*', true)]
    [InlineData("IsHiddenNameMask", 0xFF38, true)]
    [InlineData("IsHiddenNameMask", 'X', true)]
    [InlineData("IsHiddenNameMask", 'x', false)]
    [InlineData("IsHiddenNameMask", '?', false)]
    [InlineData("IsLetterMask", 'O', true)]
    [InlineData("IsLetterMask", 'o', true)]
    [InlineData("IsLetterMask", 'X', true)]
    [InlineData("IsLetterMask", 'x', true)]
    [InlineData("IsLetterMask", 0xFF2F, false)]
    [InlineData("IsLetterMask", 'Q', false)]
    [InlineData("IsUnrenderable", '?', true)]
    [InlineData("IsUnrenderable", '*', true)]
    [InlineData("IsUnrenderable", 0xFFFD, true)]
    [InlineData("IsUnrenderable", 0xFF1F, false)]
    [InlineData("IsUnrenderable", 0x25CB, false)]
    public void Masks(string member, int codePoint, bool expected) => Assert.Equal(expected, Classes[member](new Rune(codePoint)));

    [Theory]
    [InlineData("IsNameSeparator", ' ', true)]
    [InlineData("IsNameSeparator", 0x3000, true)]
    [InlineData("IsNameSeparator", 0x00B7, true)]
    [InlineData("IsNameSeparator", 0x2027, true)]
    [InlineData("IsNameSeparator", 0x30FB, true)]
    [InlineData("IsNameSeparator", 0xFF65, true)]
    [InlineData("IsNameSeparator", 0xFF0E, false)]
    [InlineData("IsNameSeparator", '-', false)]
    public void Name_separators(string member, int codePoint, bool expected) => Assert.Equal(expected, Classes[member](new Rune(codePoint)));

    [Theory]
    [InlineData("", "")]
    [InlineData("{FF10}{FF19}", "09")]
    [InlineData("{FF0F}{FF1A}", "{FF0F}{FF1A}")]
    [InlineData("{FF21}{FF11}", "{FF21}1")]
    [InlineData("{3000}", "{3000}")]
    [InlineData("{20000}{FF15}", "{20000}5")]
    public void Half_width_digits(string text, string expected) => Assert.Equal(Chars(expected), TextFolding.HalfWidthDigits(Chars(text)));

    [Theory]
    [InlineData("", "")]
    [InlineData("{FF21}{FF3A}{FF41}{FF5A}{FF10}{FF19}", "AZaz09")]
    [InlineData("{FF0C}{FF01}{FF1F}{FF1B}{FF08}{FF09}{3000}", "{FF0C}{FF01}{FF1F}{FF1B}{FF08}{FF09}{3000}")]
    [InlineData("{FF0D}{FF20}{FF3B}", "{FF0D}{FF20}{FF3B}")]
    [InlineData("{2460}{2473}", "{2460}{2473}")]
    [InlineData("{F900}", "{8C48}")]
    [InlineData("{FAD9}", "{9F8E}")]
    [InlineData("{FAFF}", "{FAFF}")]
    [InlineData("{F967}{8D77}{8A34}", "{4E0D}{8D77}{8A34}")]
    [InlineData("{FA11}", "{FA11}")]
    [InlineData("{FA6C}{FACF}{FAD0}{FAD1}{FAD5}{FAD6}{FAD7}", "{FA6C}{FACF}{FAD0}{FAD1}{FAD5}{FAD6}{FAD7}")]
    [InlineData("張文華 Chang", "張文華 Chang")]
    public void For_reading(string text, string expected)
    {
        var folded = TextFolding.ForReading(Chars(text));
        Assert.Equal(Chars(expected), folded);
        Assert.Equal(Chars(text).Length, folded.Length);
        Assert.Equal(folded, TextFolding.ForReading(folded));
    }

    [Theory]
    [InlineData("")]
    [InlineData("{FF0C}{FF1A}{FF1B}{FF1F}{FF01}{FF08}{FF09}{FF0D}{3000}")]
    [InlineData("{FA0E}{FA0F}{FA11}{FA6C}")]
    public void For_reading_returns_the_same_string_when_nothing_changes(string text)
    {
        var s = Chars(text);
        Assert.Same(s, TextFolding.ForReading(s));
        Assert.Same(s, TextFolding.HalfWidthDigits(s));
    }

    [Theory]
    [InlineData("ForReading")]
    [InlineData("HalfWidthDigits")]
    [InlineData("HalfWidthAscii")]
    [InlineData("HalfWidthAsciiAndSpace")]
    [InlineData("Nfkc")]
    [InlineData("NfkcKeepingLength")]
    [InlineData("Nfd")]
    [InlineData("Nfc")]
    [InlineData("RemoveWhiteSpace")]
    [InlineData("RemoveWhiteSpaceAndInformationSeparators")]
    [InlineData("CollapseWhiteSpace")]
    [InlineData("CollapseLineSpaces")]
    [InlineData("CompactNotes")]
    public void An_operation_keeps_a_lone_surrogate_or_a_noncharacter(string operation)
    {
        Func<string, string> op = operation switch
        {
            "ForReading" => TextFolding.ForReading,
            "HalfWidthDigits" => TextFolding.HalfWidthDigits,
            "HalfWidthAscii" => TextFolding.HalfWidthAscii,
            "HalfWidthAsciiAndSpace" => TextFolding.HalfWidthAsciiAndSpace,
            "Nfkc" => TextFolding.Nfkc,
            "NfkcKeepingLength" => s => TextFolding.NfkcKeepingLength(s),
            "Nfd" => TextFolding.Nfd,
            "Nfc" => TextFolding.Nfc,
            "RemoveWhiteSpace" => TextSpacing.RemoveWhiteSpace,
            "RemoveWhiteSpaceAndInformationSeparators" => TextSpacing.RemoveWhiteSpaceAndInformationSeparators,
            "CollapseWhiteSpace" => TextSpacing.CollapseWhiteSpace,
            "CollapseLineSpaces" => TextSpacing.CollapseLineSpaces,
            _ => TextSpacing.CompactNotes,
        };
        foreach (var odd in new[] { "\uD800", "\uDFFF", "\U0000FDD0", "\U0000FFFF", "\U0010FFFF" })
        {
            var read = op("a" + odd + "b");
            Assert.Equal("a" + odd + "b", read);
        }
        if (operation == "Nfkc") Assert.Equal("fi\U0000FFFFfi", TextFolding.Nfkc("\U0000FB01\U0000FFFF\U0000FB01"));
        if (operation == "ForReading") Assert.Equal("A\uD800A", TextFolding.ForReading("Ａ\uD800Ａ"));
    }

    [Theory]
    [InlineData("", "")]
    [InlineData("{FF01}{FF5E}", "!~")]
    [InlineData("{FF00}{FF5F}", "{FF00}{FF5F}")]
    [InlineData("{3000}", "{3000}")]
    public void Half_width_ascii(string text, string expected) => Assert.Equal(Chars(expected), TextFolding.HalfWidthAscii(Chars(text)));

    [Theory]
    [InlineData("", "")]
    [InlineData("{FF01}{FF5E}", "!~")]
    [InlineData("{FF00}{FF5F}", "{FF00}{FF5F}")]
    [InlineData("{3000}", " ")]
    [InlineData("{00A0}", "{00A0}")]
    public void Half_width_ascii_and_space(string text, string expected) =>
        Assert.Equal(Chars(expected), TextFolding.HalfWidthAsciiAndSpace(Chars(text)));

    [Theory]
    [InlineData("", "")]
    [InlineData("Wang 王大明 A1", "Wang 王大明 A1")]
    [InlineData("{3231}", "(株)")]
    public void Nfkc(string text, string expected) => Assert.Equal(Chars(expected), TextFolding.Nfkc(Chars(text)));

    [Theory]
    [InlineData("", true)]
    [InlineData("abc~{0000}{007F}", true)]
    [InlineData("{4DFF}", false)]
    [InlineData("{4E00}{9FFF}", true)]
    [InlineData("{A000}", false)]
    [InlineData("{00E9}", false)]
    public void Normalization_invariant(string text, bool expected) => Assert.Equal(expected, TextFolding.IsNormalizationInvariant(Chars(text)));

    [Theory]
    [InlineData("", false, "")]
    [InlineData("{FF21}{FF22}{FF11}", false, "AB1")]
    [InlineData("{3231}", false, "{3231}")]
    [InlineData("A01 B02", true, "a01 b02")]
    [InlineData("{20000}{FF21}01 {00C9}{0130}", true, "{20000}a01 {00C9}{0130}")]
    [InlineData("{1F14F}", true, "WC")]
    [InlineData("{1D400}", false, "{1D400}")]
    public void Nfkc_keeping_length(string text, bool lower, string expected) =>
        Assert.Equal(Chars(expected), TextFolding.NfkcKeepingLength(Chars(text), lower));

    [Theory]
    [InlineData("", "", "")]
    [InlineData("{00E9}", "e{0301}", "{00E9}")]
    [InlineData("{30B4}", "{30B3}{3099}", "{30B4}")]
    public void Canonical_forms(string text, string decomposed, string composed) =>
        Assert.Equal((Chars(decomposed), Chars(composed)), (TextFolding.Nfd(Chars(text)), TextFolding.Nfc(Chars(decomposed))));

    [Theory]
    [InlineData("", "")]
    [InlineData(" a b\t\n{3000}{00A0}c{2028}", "abc")]
    [InlineData("a{001C}b", "a{001C}b")]
    public void Remove_white_space(string text, string expected) => Assert.Equal(Chars(expected), TextSpacing.RemoveWhiteSpace(Chars(text)));

    [Theory]
    [InlineData("", "", new int[0])]
    [InlineData("a b", "ab", new[] { 0, 2 })]
    [InlineData(" {001D}x{001F}", "x", new[] { 2 })]
    [InlineData("a{001B}b", "a{001B}b", new[] { 0, 1, 2 })]
    [InlineData("{20000} b", "{20000}b", new[] { 0, 1, 3 })]
    public void Remove_white_space_and_information_separators(string text, string expected, int[] offsets)
    {
        Assert.Equal(Chars(expected), TextSpacing.RemoveWhiteSpaceAndInformationSeparators(Chars(text)));
        var (compact, at) = TextSpacing.RemoveWhiteSpaceAndInformationSeparatorsWithOffsets(Chars(text));
        Assert.Equal(Chars(expected), compact);
        Assert.Equal(offsets, at);
    }

    [Theory]
    [InlineData("", "")]
    [InlineData("  a \t\n b  ", "a b")]
    [InlineData("a{3000}{3000}b", "a b")]
    [InlineData("a{2028}{00A0}b", "a b")]
    [InlineData("a{001C}b", "a{001C}b")]
    public void Collapse_white_space(string text, string expected) => Assert.Equal(Chars(expected), TextSpacing.CollapseWhiteSpace(Chars(text)));

    [Theory]
    [InlineData("", "")]
    [InlineData(" a\t\r\f\v b ", "a b")]
    [InlineData("a{00A0}{00A0}b", "a b")]
    [InlineData("a\nb", "a\nb")]
    [InlineData("a{3000}b", "a{3000}b")]
    [InlineData(" {3000}a\n", "a")]
    public void Collapse_line_spaces(string text, string expected) => Assert.Equal(Chars(expected), TextSpacing.CollapseLineSpaces(Chars(text)));

    [Theory]
    [InlineData("  a  ", "a")]
    [InlineData("{0000}a", "a")]
    [InlineData("a \r b", "a b")]
    [InlineData("a {2028} b", "a\nb")]
    [InlineData("a\tb", "a b")]
    public void Compact_notes(string text, string expected) => Assert.Equal(Chars(expected), TextSpacing.CompactNotes(Chars(text)));

    [Theory]
    [InlineData("abc", 0, "")]
    [InlineData("abc", -1, "")]
    [InlineData("abc", 3, "abc")]
    [InlineData("abc", 2, "ab")]
    [InlineData("a{20000}b", 2, "a")]
    [InlineData("a{20000}b", 3, "a{20000}")]
    public void Head(string s, int max, string expected) => Assert.Equal(Chars(expected), TextCharacters.Head(Chars(s), max));

    [Theory]
    [InlineData("a {200B} b", "a b")]
    [InlineData("張{200B}文華", "張文華")]
    [InlineData("Cafe{0301} 葛{FE00}", "Cafe{0301} 葛{FE00}")]
    [InlineData("{FEFF}a{00AD}b{200E}", "ab")]
    [InlineData("a{2028}b{2029}c{000C}d{0085}e{000B}f", "a\nb\nc\nd\ne\nf")]
    [InlineData("19{E0020}50", "1950")]
    [InlineData("{20000} 葛{E0100}", "{20000} 葛{E0100}")]
    public void Characters_that_occupy_no_space_are_deleted_from_the_notes(string text, string compact) =>
        Assert.Equal(Chars(compact), TextSpacing.CompactNotes(Chars(text)));

    private static string Chars(string s) =>
        Regex.Replace(s, "\\{([0-9A-F]{4,5})\\}", m => char.ConvertFromUtf32(Convert.ToInt32(m.Groups[1].Value, 16)));
}

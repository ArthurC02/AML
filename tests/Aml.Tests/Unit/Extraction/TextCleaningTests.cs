using System.Text;
using System.Text.RegularExpressions;
using Aml.Core.SharedKernel;

namespace Aml.Tests.Unit.Extraction;

/// <summary>
/// The text cleaning module (extraction-and-normalization.md#text-cleaning): each character class at the first and last
/// character of its ranges and just outside them, and each operation on the boundaries of what it changes.
/// {XXXX} or {XXXXX} in a row stands for the character at that code point, so invisible ones can be read.
/// </summary>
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
        ["IsFormat"] = TextCharacters.IsFormat,
        ["IsLineBreak"] = r => r.IsBmp && TextCharacters.IsLineBreak((char)r.Value),
        ["IsNotesLineSeparator"] = TextCharacters.IsNotesLineSeparator,
        ["IsCjkSentenceEnd"] = r => r.IsBmp && TextCharacters.IsCjkSentenceEnd((char)r.Value),
        ["IsSentenceEnd"] = r => r.IsBmp && TextCharacters.IsSentenceEnd((char)r.Value),
        ["IsSentenceOrLineEnd"] = r => r.IsBmp && TextCharacters.IsSentenceOrLineEnd((char)r.Value),
        ["IsMaskSymbol"] = r => r.IsBmp && TextCharacters.IsMaskSymbol((char)r.Value),
        ["IsMaskedFormMask"] = r => r.IsBmp && TextCharacters.IsMaskedFormMask((char)r.Value),
        ["IsHiddenNameMask"] = r => r.IsBmp && TextCharacters.IsHiddenNameMask((char)r.Value),
        ["IsLetterMask"] = r => r.IsBmp && TextCharacters.IsLetterMask((char)r.Value),
        ["IsUnrenderable"] = TextCharacters.IsUnrenderable,
        ["IsNameSeparator"] = r => r.IsBmp && TextCharacters.IsNameSeparator((char)r.Value),
        ["IsNameHyphen"] = TextCharacters.IsNameHyphen,
    };

    [Theory]
    [InlineData("IsFullWidthDigit", 0xFF0F, false)]
    [InlineData("IsFullWidthDigit", 0xFF10, true)]
    [InlineData("IsFullWidthDigit", 0xFF19, true)]
    [InlineData("IsFullWidthDigit", 0xFF1A, false)]
    [InlineData("IsFullWidthDigit", '0', false)]
    [InlineData("IsNoncharacter", 0xFDCF, false)]
    [InlineData("IsNoncharacter", 0xFDD0, true)]
    [InlineData("IsNoncharacter", 0xFDEF, true)]
    [InlineData("IsNoncharacter", 0xFDF0, false)]
    [InlineData("IsNoncharacter", 0xFFFD, false)]
    [InlineData("IsNoncharacter", 0xFFFE, true)]
    [InlineData("IsNoncharacter", 0xFFFF, true)]
    [InlineData("IsNoncharacter", 0x1FFFE, true)]
    [InlineData("IsNoncharacter", 0x10FFFF, true)]
    [InlineData("IsNoncharacter", 0x20000, false)]
    [InlineData("IsDecimalDigit", '0', true)]
    [InlineData("IsDecimalDigit", 0x0665, true)]
    [InlineData("IsDecimalDigit", 0xFF15, true)]
    [InlineData("IsDecimalDigit", 0x1D7DD, true)]            // mathematical double-struck five, a surrogate pair
    [InlineData("IsDecimalDigit", 0x3007, false)]            // 〇 is a letter number, not a decimal digit
    [InlineData("IsDecimalDigit", 0x2460, false)]            // ① is another number
    [InlineData("IsDecimalDigit", 'a', false)]
    public void Digits(string member, int codePoint, bool expected) => Assert.Equal(expected, Classes[member](new Rune(codePoint)));

    [Theory]
    [InlineData("3{0665}", 0, 1, true)]
    [InlineData("{0665}3", 1, 1, true)]
    [InlineData("3{1D7DD}", 0, 1, true)]
    [InlineData("{1D7DD}3", 2, 1, true)]
    [InlineData("a3b", 1, 1, false)]
    [InlineData("3", 0, 1, false)]
    [InlineData("", 0, 0, false)]
    public void Touching_a_decimal_digit(string text, int index, int length, bool expected) =>
        Assert.Equal(expected, TextCharacters.TouchesDecimalDigit(Chars(text), index, length));

    [Theory]
    [InlineData("IsCjk", 0x33FF, false)]
    [InlineData("IsCjk", 0x3400, true)]
    [InlineData("IsCjk", 0x4DC0, true)]                      // a Yijing hexagram, between Extension A and Unified
    [InlineData("IsCjk", 0x9FFF, true)]
    [InlineData("IsCjk", 0xA000, false)]
    [InlineData("IsCjk", 0xF900, false)]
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
    [InlineData("IsCjkOrSupplementaryIdeograph", 0x33FF, false)]
    [InlineData("IsCjkOrSupplementaryIdeograph", 0x3400, true)]
    [InlineData("IsCjkOrSupplementaryIdeograph", 0x4DC0, true)]
    [InlineData("IsCjkOrSupplementaryIdeograph", 0x9FFF, true)]
    [InlineData("IsCjkOrSupplementaryIdeograph", 0xA000, false)]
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
    [InlineData("IsNameTermIdeograph", 0xE000, true)]        // the private use area: 造字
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
    [InlineData("IsWhiteSpaceOrInformationSeparator", 0x0020, true)]
    [InlineData("IsWhiteSpaceOrInformationSeparator", 0x00A0, true)]
    [InlineData("IsWhiteSpaceOrInformationSeparator", 0x3000, true)]
    [InlineData("IsWhiteSpaceOrInformationSeparator", 0x200B, false)]
    [InlineData("IsWhiteSpaceOrInformationSeparator", 'a', false)]
    [InlineData("IsNotesBlank", 0x0000, true)]
    [InlineData("IsNotesBlank", 0x0009, true)]
    [InlineData("IsNotesBlank", 0x0020, true)]
    [InlineData("IsNotesBlank", 0x007F, true)]
    [InlineData("IsNotesBlank", 0x3000, true)]
    [InlineData("IsNotesBlank", 0x200B, false)]              // occupies no space: a format character, deleted instead
    [InlineData("IsNotesBlank", 'a', false)]
    [InlineData("IsFormat", 0x200B, true)]
    [InlineData("IsFormat", 0x00AD, true)]
    [InlineData("IsFormat", 0xFEFF, true)]
    [InlineData("IsFormat", 0xE0020, true)]
    [InlineData("IsFormat", 0x0020, false)]
    [InlineData("IsFormat", 0x0301, false)]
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
    [InlineData("IsLineBreak", 0x0020, false)]
    [InlineData("IsNotesLineSeparator", 0x0009, false)]
    [InlineData("IsNotesLineSeparator", 0x000A, true)]
    [InlineData("IsNotesLineSeparator", 0x000B, true)]
    [InlineData("IsNotesLineSeparator", 0x000C, true)]
    [InlineData("IsNotesLineSeparator", 0x000D, false)]      // the difference from IsLineBreak
    [InlineData("IsNotesLineSeparator", 0x0085, true)]
    [InlineData("IsNotesLineSeparator", 0x2028, true)]
    [InlineData("IsNotesLineSeparator", 0x2029, true)]
    [InlineData("IsCjkSentenceEnd", 0x3002, true)]           // 。
    [InlineData("IsCjkSentenceEnd", 0xFF01, true)]           // ！
    [InlineData("IsCjkSentenceEnd", 0xFF1F, true)]           // ？
    [InlineData("IsCjkSentenceEnd", 0xFF1B, true)]           // ；
    [InlineData("IsCjkSentenceEnd", '!', false)]
    [InlineData("IsCjkSentenceEnd", '\n', false)]
    [InlineData("IsCjkSentenceEnd", 0xFF0C, false)]          // ，
    [InlineData("IsSentenceEnd", 0x3002, true)]
    [InlineData("IsSentenceEnd", 0xFF1B, true)]
    [InlineData("IsSentenceEnd", '!', true)]
    [InlineData("IsSentenceEnd", '?', true)]
    [InlineData("IsSentenceEnd", ';', true)]
    [InlineData("IsSentenceEnd", '.', false)]
    [InlineData("IsSentenceEnd", 0x2026, false)]             // …
    [InlineData("IsSentenceEnd", '\n', false)]
    [InlineData("IsSentenceOrLineEnd", '\n', true)]
    [InlineData("IsSentenceOrLineEnd", ';', true)]
    [InlineData("IsSentenceOrLineEnd", 0x3002, true)]
    [InlineData("IsSentenceOrLineEnd", '\r', false)]
    public void Line_and_sentence_ends(string member, int codePoint, bool expected) => Assert.Equal(expected, Classes[member](new Rune(codePoint)));

    [Theory]
    [InlineData("IsMaskSymbol", 0x25CB, true)]               // ○
    [InlineData("IsMaskSymbol", 0x3007, true)]               // 〇
    [InlineData("IsMaskSymbol", 0x25EF, true)]               // ◯
    [InlineData("IsMaskSymbol", 0x25CF, true)]               // ●
    [InlineData("IsMaskSymbol", 0x00D7, true)]               // ×
    [InlineData("IsMaskSymbol", 0xFF2F, false)]              // Ｏ
    [InlineData("IsMaskSymbol", 'O', false)]
    [InlineData("IsMaskSymbol", 0xFF0A, false)]              // ＊
    [InlineData("IsMaskedFormMask", 0x25CB, true)]
    [InlineData("IsMaskedFormMask", 0x00D7, true)]
    [InlineData("IsMaskedFormMask", 0xFF2F, true)]
    [InlineData("IsMaskedFormMask", 'O', true)]
    [InlineData("IsMaskedFormMask", 'o', false)]
    [InlineData("IsMaskedFormMask", 0xFF0A, false)]
    [InlineData("IsHiddenNameMask", 0x25CB, true)]
    [InlineData("IsHiddenNameMask", 'O', true)]
    [InlineData("IsHiddenNameMask", 0xFF0A, true)]
    [InlineData("IsHiddenNameMask", '*', true)]
    [InlineData("IsHiddenNameMask", 0xFF38, true)]           // Ｘ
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
    [InlineData("IsUnrenderable", 0xFF1F, false)]            // ？ before NFKC
    [InlineData("IsUnrenderable", 0x25CB, false)]
    public void Masks(string member, int codePoint, bool expected) => Assert.Equal(expected, Classes[member](new Rune(codePoint)));

    [Theory]
    [InlineData("IsNameSeparator", ' ', true)]
    [InlineData("IsNameSeparator", 0x3000, true)]
    [InlineData("IsNameSeparator", 0x00B7, true)]            // ·
    [InlineData("IsNameSeparator", 0x2027, true)]            // ‧
    [InlineData("IsNameSeparator", 0x30FB, true)]            // ・
    [InlineData("IsNameSeparator", 0xFF65, true)]            // ･
    [InlineData("IsNameSeparator", 0xFF0E, false)]           // ．
    [InlineData("IsNameSeparator", '-', false)]
    [InlineData("IsNameHyphen", '-', true)]
    [InlineData("IsNameHyphen", 0x2010, true)]               // ‐
    [InlineData("IsNameHyphen", 0x2011, true)]               // ‑
    [InlineData("IsNameHyphen", 0xFF0D, true)]               // －
    [InlineData("IsNameHyphen", 0x2012, false)]              // ‒
    [InlineData("IsNameHyphen", 0x2014, false)]              // —
    public void Name_separators_and_hyphens(string member, int codePoint, bool expected) => Assert.Equal(expected, Classes[member](new Rune(codePoint)));

    // The sets that are strings, for SearchValues, Split and regex classes.
    [Theory]
    [InlineData("CjkSentenceEnds", "。！？；")]
    [InlineData("CjkSentenceOrLineEnds", "。！？；\n")]
    [InlineData("SentenceOrLineEnds", "。！？；!?;\n")]
    [InlineData("InlineSpaces", " {3000}\t")]
    [InlineData("PageNameMasks", "{25CB}{25EF}")]
    [InlineData("IdNumberMasks", "*{FF0A}{25CB}{FF2F}O")]
    [InlineData("AddressMasks", "{25CB}{FF2F}O{3007}")]
    [InlineData("StageNameMasks", "{25CB}")]
    [InlineData("NewsNameDots", "{00B7}{FF0E}{30FB}{2027}{2022}")]
    [InlineData("NameTermSeparators", " -,.{00B7}")]
    public void Character_sets(string member, string expected) =>
        Assert.Equal(Chars(expected), (string)typeof(TextCharacters).GetField(member)!.GetRawConstantValue()!);

    [Theory]
    [InlineData("", "")]
    [InlineData("{FF10}{FF19}", "09")]
    [InlineData("{FF0F}{FF1A}", "{FF0F}{FF1A}")]
    [InlineData("{FF21}{FF11}", "{FF21}1")]                  // letters stay full width
    [InlineData("{3000}", "{3000}")]
    [InlineData("{20000}{FF15}", "{20000}5")]
    public void Half_width_digits(string text, string expected) => Assert.Equal(Chars(expected), TextFolding.HalfWidthDigits(Chars(text)));

    [Theory]
    [InlineData("", "")]
    [InlineData("{FF21}{FF11}", "A1")]
    [InlineData("{FF21}{FF3A}{FF41}{FF5A}{FF10}{FF19}", "AZaz09")]
    [InlineData("{FF0C}{FF01}{FF1F}{FF1B}{FF08}{FF09}{3000}", "{FF0C}{FF01}{FF1F}{FF1B}{FF08}{FF09}{3000}")] // punctuation and the ideographic space stay
    [InlineData("{FF0D}{FF20}{FF3B}", "{FF0D}{FF20}{FF3B}")]   // the full-width hyphen and the neighbours of the letters stay
    [InlineData("{2460}{2473}", "{2460}{2473}")]               // circled numbers stay
    [InlineData("{F900}", "{8C48}")]                           // the first of the compatibility block
    [InlineData("{FAD9}", "{9F8E}")]                           // the last assigned one
    [InlineData("{FAFF}", "{FAFF}")]                           // the block's last code point, unassigned
    [InlineData("{F967}{8D77}{8A34}", "{4E0D}{8D77}{8A34}")]   // 不起訴 with the compatibility form of 不
    [InlineData("{F9E1}", "{674E}")]                           // 李
    [InlineData("{FA11}", "{FA11}")]                           // NFKC is itself
    [InlineData("{FA6C}{FACF}{FAD0}{FAD1}{FAD5}{FAD6}{FAD7}", "{FA6C}{FACF}{FAD0}{FAD1}{FAD5}{FAD6}{FAD7}")] // NFKC is a supplementary character
    [InlineData("張文華 Chang", "張文華 Chang")]
    public void For_reading(string text, string expected)
    {
        var folded = TextFolding.ForReading(Chars(text));
        Assert.Equal(Chars(expected), folded);
        Assert.Equal(Chars(text).Length, folded.Length);
        Assert.Equal(folded, TextFolding.ForReading(folded));
    }

    [Theory]
    [InlineData("張文華（45歲），涉嫌詐欺。")]
    [InlineData("")]
    [InlineData("{FA0E}{FA0F}{FA11}{FA6C}")]                             // compatibility ideographs that map to themselves or out of the BMP
    [InlineData("{FF0C}{FF1A}{FF1B}{FF1F}{FF01}{FF08}{FF09}{FF0D}{3000}")] // full-width punctuation only
    [InlineData("張文華{FA0E}，涉嫌{FF1A}詐欺{FA11}。")]
    public void For_reading_returns_the_same_string_when_nothing_changes(string text)
    {
        var s = Chars(text);
        Assert.Same(s, TextFolding.ForReading(s));
        Assert.Same(s, TextFolding.HalfWidthDigits(s));
    }

    // The fold is per character: a full-width letter or digit to ASCII, a compatibility ideograph to its NFKC when that is
    // one BMP character; everything else as written.
    private static string ReadingFoldReference(string s) => string.Concat(s.Select(c =>
        c is (>= '０' and <= '９') or (>= 'Ａ' and <= 'Ｚ') or (>= 'ａ' and <= 'ｚ') ? (char)(c - 0xFEE0)
        : c is >= (char)0xF900 and <= (char)0xFAFF && c.ToString().Normalize(NormalizationForm.FormKC) is { Length: 1 } n ? n[0]
        : c));

    [Fact]
    public void For_reading_is_the_per_character_fold()
    {
        const string prefix = "張文華（45歲），涉嫌詐欺：遭臺北地檢署提起公訴；是否上訴？法院判處有期徒刑三年。李小明到庭作證，否認犯行！王大明遭羈押二個月。";
        Assert.Equal(64, prefix.Length);
        for (var c = 0; c <= 0xFFFF; c++)
            foreach (var s in new[] { ((char)c).ToString(), prefix + (char)c })
                Assert.Equal(ReadingFoldReference(s), TextFolding.ForReading(s));
        // Seeded random strings drawn mostly from the characters the fold looks at, and their neighbours.
        string[] pools = ["０９ＡＺａｚ＠［｀｛，：；？！（）　", Chars("{F900}{F967}{F9E1}{FA0E}{FA0F}{FA11}{FA6C}{FAD9}{FAFF}{F8FF}{FB00}"), "張文華李小明不起訴", "A1 ,.-"];
        var random = new Random(138);
        for (var i = 0; i < 20_000; i++)
        {
            var pool = Enumerable.Range(0, random.Next(0, 80)).Select(_ => pools[random.Next(pools.Length)]);
            var s = new string([.. pool.Select(p => p[random.Next(p.Length)])]);
            Assert.Equal(ReadingFoldReference(s), TextFolding.ForReading(s));
        }
    }

    // The models read the same input whether or not the reading fold came first (both flags, every BMP code point).
    [Fact]
    public void For_reading_leaves_the_models_input_unchanged()
    {
        for (var c = 0; c <= 0xFFFF; c++)
        {
            var s = ((char)c).ToString();
            foreach (var lower in new[] { false, true })
                Assert.Equal(TextFolding.NfkcKeepingLength(s, lower), TextFolding.NfkcKeepingLength(TextFolding.ForReading(s), lower));
        }
    }

    // The models' input never fails on a character normalization refuses: every BMP code point (lone surrogates and
    // noncharacters among them) and the noncharacters at the end of every supplementary plane keep their length, and a lone
    // surrogate or a noncharacter stays as written, with both flags.
    [Fact]
    public void Nfkc_keeping_length_never_throws_and_keeps_what_normalization_refuses()
    {
        var texts = Enumerable.Range(0, 0x10000).Select(c => ((char)c).ToString())
            .Concat(Enumerable.Range(1, 16).SelectMany(plane => new[] { char.ConvertFromUtf32((plane << 16) | 0xFFFE), char.ConvertFromUtf32((plane << 16) | 0xFFFF) }));
        foreach (var s in texts)
            foreach (var lower in new[] { false, true })
            {
                var read = TextFolding.NfkcKeepingLength(s, lower);
                Assert.Equal(s.Length, read.Length);
                if (!Rune.TryGetRuneAt(s, 0, out var r) || TextCharacters.IsNoncharacter(r)) Assert.Equal(s, read);
            }
    }

    // Every operation of the module on a lone surrogate (U+D800, U+DFFF) and on noncharacters (U+FDD0, U+FFFF, U+10FFFF):
    // none throws and each such character stays as written; the text around it is cleaned as usual.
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
        // Around it the text is still cleaned: ﬁ is fi to NFKC, Ａ is A to the reading fold.
        if (operation == "Nfkc") Assert.Equal("fi\U0000FFFFfi", TextFolding.Nfkc("\U0000FB01\U0000FFFF\U0000FB01"));
        if (operation == "ForReading") Assert.Equal("A\uD800A", TextFolding.ForReading("Ａ\uD800Ａ"));
    }

    [Theory]
    [InlineData("", "")]
    [InlineData("{FF01}{FF5E}", "!~")]
    [InlineData("{FF00}{FF5F}", "{FF00}{FF5F}")]
    [InlineData("{FF21}{FF10}", "A0")]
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
    [InlineData("{FF21}{FF22}", "AB")]
    [InlineData("{3231}", "(株)")]                           // longer
    [InlineData("{FB01}", "fi")]
    [InlineData("{2460}", "1")]
    [InlineData("{3000}", " ")]
    [InlineData("{FA11}", "{FA11}")]                         // a compatibility ideograph that stays itself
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
    [InlineData("{3231}", false, "{3231}")]                  // NFKC (株) is longer: kept as written
    [InlineData("A01 B02", true, "a01 b02")]
    [InlineData("{20000}{FF21}01 {00C9}{0130}", true, "{20000}a01 {00C9}{0130}")]
    [InlineData("{1F14F}", true, "WC")]                      // two letters from two units: same length, not lowered
    [InlineData("{1D400}", false, "{1D400}")]                // one letter from two units: shorter, kept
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
    [InlineData("a{200B}b", "a{200B}b")]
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
    [InlineData("a{200B}b", "a{200B}b")]
    [InlineData("a{001C}b", "a{001C}b")]
    public void Collapse_white_space(string text, string expected) => Assert.Equal(Chars(expected), TextSpacing.CollapseWhiteSpace(Chars(text)));

    [Theory]
    [InlineData("", "")]
    [InlineData(" a\t\r\f\v b ", "a b")]
    [InlineData("a{00A0}{00A0}b", "a b")]
    [InlineData("a\nb", "a\nb")]
    [InlineData("a{3000}b", "a{3000}b")]
    [InlineData(" {3000}a\n", "a")]                          // the ends are trimmed of any white space
    public void Collapse_line_spaces(string text, string expected) => Assert.Equal(Chars(expected), TextSpacing.CollapseLineSpaces(Chars(text)));

    [Theory]
    [InlineData("", "")]
    [InlineData("  a  ", "a")]
    [InlineData("{0000}a", "a")]
    [InlineData("a \r b", "a b")]                            // CR is a blank here, not a line break
    [InlineData("a{000B}b", "a\nb")]
    [InlineData("a {2028} b", "a\nb")]
    [InlineData("a\tb", "a b")]
    [InlineData("a{200B}{3000}b", "a b")]
    public void Compact_notes(string text, string expected) => Assert.Equal(Chars(expected), TextSpacing.CompactNotes(Chars(text)));

    [Theory]
    [InlineData(0, "")]
    [InlineData(1, "{3000}")]
    [InlineData(3, "{3000}{3000}{3000}")]
    public void Blank(int length, string expected) => Assert.Equal(Chars(expected), TextSpacing.Blank(length));

    // The one cut: the first max UTF-16 units, one fewer where the cut would split a surrogate pair; nothing for a max of 0
    // or below. {20000} is one character of two units.
    [Theory]
    [InlineData("abc", 0, "")]
    [InlineData("abc", -1, "")]
    [InlineData("", 0, "")]
    [InlineData("abc", 3, "abc")]
    [InlineData("abc", 4, "abc")]
    [InlineData("abc", 2, "ab")]
    [InlineData("a{20000}b", 2, "a")]
    [InlineData("a{20000}b", 3, "a{20000}")]
    [InlineData("{20000}", 1, "")]
    public void Head(string s, int max, string expected) => Assert.Equal(Chars(expected), TextCharacters.Head(Chars(s), max));

    private static string Chars(string s) =>
        Regex.Replace(s, "\\{([0-9A-F]{4,5})\\}", m => char.ConvertFromUtf32(Convert.ToInt32(m.Groups[1].Value, 16)));
}

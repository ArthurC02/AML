using System.Globalization;
using System.Text;

namespace Aml.Core.SharedKernel.TextCleaning;

/// <summary>Sets that differ for one notion stay apart until unified with measurement (extraction-and-normalization.md#text-cleaning).</summary>
public static class TextCharacters
{
    /// <summary>One unit fewer where the cut would split a surrogate pair: a cut text never ends in half a character.</summary>
    public static string Head(string s, int max) =>
        max <= 0 ? "" : s.Length <= max ? s : s[..(char.IsHighSurrogate(s[max - 1]) ? max - 1 : max)];

    public static bool IsFullWidthDigit(char c) => c is >= '０' and <= '９';

    /// <summary>Judged on a whole rune (𝟝 U+1D7DD is one).</summary>
    public static bool IsDecimalDigit(Rune r) => Rune.GetUnicodeCategory(r) == UnicodeCategory.DecimalDigitNumber;

    /// <summary>3٥ and 3𝟝 are one mixed number, so their ASCII part is not read alone.</summary>
    public static bool TouchesDecimalDigit(string text, int index, int length) =>
        DecimalDigitAt(text.AsSpan(0, index), last: true) || DecimalDigitAt(text.AsSpan(index + length), last: false);

    private static bool DecimalDigitAt(ReadOnlySpan<char> s, bool last) =>
        !s.IsEmpty && (last ? Rune.DecodeLastFromUtf16(s, out var r, out _) : Rune.DecodeFromUtf16(s, out r, out _)) == System.Buffers.OperationStatus.Done
        && IsDecimalDigit(r);

    // Five ideograph ranges, each kept for its users; the news models' tokenizer has a sixth, BERT's, in its adapter.

    /// <summary>U+3400..U+9FFF in one UTF-16 unit, the Yijing hexagrams included.</summary>
    public static bool IsCjk(char c) => c is >= '㐀' and <= '鿿';

    /// <summary>The block of regex \p{IsCJKUnifiedIdeographs}.</summary>
    public static bool IsCjkUnified(char c) => c is >= '一' and <= '鿿';

    /// <summary>With the compatibility ideographs (﨑 U+FA11 stays itself under NFKC) and the supplementary planes; no hexagrams.</summary>
    public static bool IsHanIdeograph(Rune r) =>
        r.Value is >= 0x3400 and <= 0x4DBF or >= 0x4E00 and <= 0x9FFF or >= 0xF900 and <= 0xFAFF or >= 0x20000 and <= 0x3FFFF;

    public static bool IsCjkOrSupplementaryIdeograph(Rune r) => (r.IsBmp && IsCjk((char)r.Value)) || r.Value is >= 0x20000 and <= 0x3FFFF;

    /// <summary>With the private use area (造字, bank-defined characters for names).</summary>
    public static bool IsNameTermIdeograph(Rune r) => r.Value is >= 0x3400 and <= 0x9FFF or >= 0xE000 and <= 0xFAFF or >= 0x20000 and <= 0x323AF;

    public const char IdeographicSpace = '　';

    public const string InlineSpaces = " 　\t";

    public static bool IsWhiteSpaceOrInformationSeparator(char c) => char.IsWhiteSpace(c) || c is >= '\u001C' and <= '\u001F';

    public static bool IsNotesBlank(Rune r) => Rune.IsWhiteSpace(r) || Rune.IsControl(r);

    public static bool IsFormat(Rune r) => Rune.GetUnicodeCategory(r) == UnicodeCategory.Format;

    /// <summary>string.Normalize refuses U+FFFE, so the folds keep every noncharacter as written (extraction-and-normalization.md#text-cleaning).</summary>
    public static bool IsNoncharacter(Rune r) => r.Value is >= 0xFDD0 and <= 0xFDEF || (r.Value & 0xFFFE) == 0xFFFE;

    public static bool IsLineBreak(char c) => c is '\r' or '\n' or '\v' or '\f' or NextLine or LineSeparator or ParagraphSeparator;

    private const char NextLine = (char)0x85, LineSeparator = (char)0x2028, ParagraphSeparator = (char)0x2029;

    /// <summary>Without CR: the notes' lines are split before, so no CR reaches it; VT does, inside a line.</summary>
    public static bool IsNotesLineSeparator(Rune r) => r.Value is 0x0A or 0x0B or 0x0C or 0x85 or 0x2028 or 0x2029;

    public const string CjkSentenceEnds = "。！？；";

    public const string CjkSentenceOrLineEnds = CjkSentenceEnds + "\n";

    public const string SentenceOrLineEnds = CjkSentenceEnds + "!?;\n";

    public static bool IsCjkSentenceEnd(char c) => c is '。' or '！' or '？' or '；';

    /// <summary>The stage classifier's sentences, as prep_stage.py cuts them.</summary>
    public static bool IsSentenceEnd(char c) => IsCjkSentenceEnd(c) || c is '!' or '?' or ';';

    public static bool IsSentenceOrLineEnd(char c) => IsSentenceEnd(c) || c == '\n';

    /// <summary>〇 is also the numeral zero; only a name reads it as a mask.</summary>
    public static bool IsMaskSymbol(char c) => c is '○' or '〇' or '◯' or '●' or '×';

    public const char MaskedFormMask = '○';

    public static bool IsMaskedFormMask(char c) => IsMaskSymbol(c) || c is 'Ｏ' or 'O';

    public static bool IsHiddenNameMask(char c) => IsMaskedFormMask(c) || c is '＊' or '*' or 'Ｘ' or 'X';

    /// <summary>A mask only beside an ideograph.</summary>
    public static bool IsLetterMask(char c) => c is 'O' or 'o' or 'X' or 'x';

    /// <summary>A character the source could not render.</summary>
    public static bool IsUnrenderable(Rune r) => r.Value is '?' or '*' or 0xFFFD;

    public const string PageNameMasks = "○◯";

    /// <summary>Only after an ID number's first letter; O because the reading fold turns Ｏ into O.</summary>
    public const string IdNumberMasks = "*＊○ＯO";

    public const string AddressMasks = "○ＯO〇";

    public const string StageNameMasks = "○";

    public const char WordMask = '某';

    public const char IdeographicZero = '〇';

    public static bool IsNameSeparator(char c) => char.IsWhiteSpace(c) || c is '·' or '‧' or '・' or '･';

    /// <summary>A transliterated name's dots in news: unlike <see cref="IsNameSeparator"/>, with ． and • and without ･.</summary>
    public const string NewsNameDots = "·．・‧•";

    public const string NameTermSeparators = " -,.·";

    public static bool IsNameHyphen(Rune r) => r.Value is '-' or '‐' or '‑' or '－';
}

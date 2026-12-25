using System.Globalization;
using System.Text;

namespace Aml.Core.SharedKernel.TextCleaning;

public static class TextCharacters
{
    public static string Head(string s, int max) =>
        max <= 0 ? "" : s.Length <= max ? s : s[..(char.IsHighSurrogate(s[max - 1]) ? max - 1 : max)];

    public static bool IsFullWidthDigit(char c) => c is >= '０' and <= '９';

    public static bool IsDecimalDigit(Rune r) => Rune.GetUnicodeCategory(r) == UnicodeCategory.DecimalDigitNumber;

    public static bool TouchesDecimalDigit(string text, int index, int length) =>
        DecimalDigitAt(text.AsSpan(0, index), last: true) || DecimalDigitAt(text.AsSpan(index + length), last: false);

    private static bool DecimalDigitAt(ReadOnlySpan<char> s, bool last) =>
        !s.IsEmpty && (last ? Rune.DecodeLastFromUtf16(s, out var r, out _) : Rune.DecodeFromUtf16(s, out r, out _)) == System.Buffers.OperationStatus.Done
        && IsDecimalDigit(r);

    public static bool IsCjk(char c) => c is >= '㐀' and <= '鿿';

    public static bool IsCjkUnified(char c) => c is >= '一' and <= '鿿';

    public static bool IsHanIdeograph(Rune r) =>
        r.Value is >= 0x3400 and <= 0x4DBF or >= 0x4E00 and <= 0x9FFF or >= 0xF900 and <= 0xFAFF or >= 0x20000 and <= 0x3FFFF;

    public static bool IsCjkOrSupplementaryIdeograph(Rune r) => (r.IsBmp && IsCjk((char)r.Value)) || r.Value is >= 0x20000 and <= 0x3FFFF;

    public static bool IsNameTermIdeograph(Rune r) => r.Value is >= 0x3400 and <= 0x9FFF or >= 0xE000 and <= 0xFAFF or >= 0x20000 and <= 0x323AF;

    public const char IdeographicSpace = '　';

    public const string InlineSpaces = " 　\t";

    public static bool IsWhiteSpaceOrInformationSeparator(char c) => char.IsWhiteSpace(c) || c is >= '\u001C' and <= '\u001F';

    public static bool IsNotesBlank(Rune r) => Rune.IsWhiteSpace(r) || Rune.IsControl(r);

    public static bool IsFormat(Rune r) => Rune.GetUnicodeCategory(r) == UnicodeCategory.Format;

    public static bool IsNoncharacter(Rune r) => r.Value is >= 0xFDD0 and <= 0xFDEF || (r.Value & 0xFFFE) == 0xFFFE;

    public static bool IsLineBreak(char c) => c is '\r' or '\n' or '\v' or '\f' or NextLine or LineSeparator or ParagraphSeparator;

    private const char NextLine = (char)0x85, LineSeparator = (char)0x2028, ParagraphSeparator = (char)0x2029;

    public static bool IsNotesLineSeparator(Rune r) => r.Value is 0x0A or 0x0B or 0x0C or 0x85 or 0x2028 or 0x2029;

    public const string CjkSentenceEnds = "。！？；";

    public const string CjkSentenceOrLineEnds = CjkSentenceEnds + "\n";

    public const string SentenceOrLineEnds = CjkSentenceEnds + "!?;\n";

    public static bool IsCjkSentenceEnd(char c) => c is '。' or '！' or '？' or '；';

    public static bool IsSentenceEnd(char c) => IsCjkSentenceEnd(c) || c is '!' or '?' or ';';

    public static bool IsSentenceOrLineEnd(char c) => IsSentenceEnd(c) || c == '\n';

    public static bool IsMaskSymbol(char c) => c is '○' or '〇' or '◯' or '●' or '×';

    public const char MaskedFormMask = '○';

    public static bool IsMaskedFormMask(char c) => IsMaskSymbol(c) || c is 'Ｏ' or 'O';

    public static bool IsHiddenNameMask(char c) => IsMaskedFormMask(c) || c is '＊' or '*' or 'Ｘ' or 'X';

    public static bool IsLetterMask(char c) => c is 'O' or 'o' or 'X' or 'x';

    public static bool IsUnrenderable(Rune r) => r.Value is '?' or '*' or 0xFFFD;

    public const string PageNameMasks = "○◯";

    public const string IdNumberMasks = "*＊○ＯO";

    public const string AddressMasks = "○ＯO〇";

    public const string StageNameMasks = "○";

    public const char WordMask = '某';

    public const char IdeographicZero = '〇';

    public static bool IsNameSeparator(char c) => char.IsWhiteSpace(c) || c is '·' or '‧' or '・' or '･';

    public const string NewsNameDots = "·．・‧•";

    public const string NameTermSeparators = " -,.·";
}

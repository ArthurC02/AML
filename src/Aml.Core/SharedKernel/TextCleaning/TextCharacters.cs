using System.Globalization;
using System.Text;

namespace Aml.Core.SharedKernel.TextCleaning;

public static class TextCharacters
{
    public const char IdeographicSpace = '　';
    public const string InlineSpaces = " 　\t";
    private const char NextLine = (char)0x85, LineSeparator = (char)0x2028, ParagraphSeparator = (char)0x2029;

    public const string CjkSentenceEnds = "。！？；";
    public const string CjkSentenceOrLineEnds = CjkSentenceEnds + "\n";
    public const string SentenceOrLineEnds = CjkSentenceEnds + "!?;\n";

    public const char MaskedFormMask = '○';
    public const string LetterMasks = "OoXx";
    public const string PageNameMasks = "○◯";
    public const string IdNumberMasks = "*＊○ＯO";
    public const string AddressMasks = "○ＯO〇";
    public const string StageNameMasks = "○";
    public const char WordMask = '某';

    public const char IdeographicZero = '〇';
    public const string NewsNameDots = "·．・‧•";
    public const string NameTermSeparators = " -,.·";

    public static readonly char[] WhiteSpace = AllWhere(char.IsWhiteSpace);
    public static readonly char[] NameSeparators = AllWhere(IsNameSeparator);

    private static char[] AllWhere(Func<char, bool> member) => [.. Enumerable.Range(0, char.MaxValue + 1).Select(c => (char)c).Where(member)];

    public static string Head(string s, int max)
    {
        if (max <= 0) return "";
        if (s.Length <= max) return s;
        return char.IsHighSurrogate(s[max - 1]) ? s[..(max - 1)] : s[..max];
    }

    public static int RuneLengthAt(string s, int at) => char.IsSurrogatePair(s, at) ? 2 : 1;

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

    public static bool IsWhiteSpaceOrInformationSeparator(char c) => char.IsWhiteSpace(c) || c is >= '\u001C' and <= '\u001F';

    public static bool IsNotesBlank(Rune r) => Rune.IsWhiteSpace(r) || Rune.IsControl(r);

    public static bool IsVisibleAscii(char c) => c is > ' ' and < '\u007f';

    public static bool IsNameCharacter(Rune r) => Rune.IsLetterOrDigit(r) || Rune.GetUnicodeCategory(r) == UnicodeCategory.PrivateUse;

    public static bool IsFormat(Rune r) => Rune.GetUnicodeCategory(r) == UnicodeCategory.Format;

    public static bool IsNoncharacter(Rune r) => r.Value is >= 0xFDD0 and <= 0xFDEF || (r.Value & 0xFFFE) == 0xFFFE;

    public static bool IsLineBreak(char c) => c is '\r' or '\n' or '\v' or '\f' or NextLine or LineSeparator or ParagraphSeparator;

    public static bool IsNotesLineSeparator(Rune r) => r.Value is 0x0A or 0x0B or 0x0C or 0x85 or 0x2028 or 0x2029;

    public static bool IsCjkSentenceEnd(char c) => c is '。' or '！' or '？' or '；';

    public static bool IsSentenceEnd(char c) => IsCjkSentenceEnd(c) || c is '!' or '?' or ';';

    public static bool IsSentenceOrLineEnd(char c) => IsSentenceEnd(c) || c == '\n';

    public static bool IsMaskSymbol(char c) => c is '○' or '〇' or '◯' or '●' or '×';

    public static bool IsMaskedFormMask(char c) => IsMaskSymbol(c) || c is 'Ｏ' or 'O';

    public static bool IsHiddenNameMask(char c) => IsMaskedFormMask(c) || c is '＊' or '*' or 'Ｘ' or 'X';

    public static bool IsLetterMask(char c) => LetterMasks.Contains(c);

    public static bool IsUnrenderable(Rune r) => r.Value is '?' or '*' or 0xFFFD;

    public static bool IsNameSeparator(char c) => char.IsWhiteSpace(c) || c is '·' or '‧' or '・' or '･';
}

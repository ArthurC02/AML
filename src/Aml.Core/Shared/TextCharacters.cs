using System.Globalization;
using System.Text;

namespace Aml.Core.Shared;

/// <summary>
/// Text cleaning, the definitions: every character class that reading and comparing text uses, in one place
/// (extraction-and-normalization.md#text-cleaning). The operations are in <see cref="TextFolding"/> (width and Unicode forms)
/// and <see cref="TextSpacing"/> (white space). Where readers use different characters for one notion today, each set is its
/// own member named for what it holds, and its comment names its users: the differences are current behaviour, kept until
/// the sets are unified with measurement (poc-delivery-plan.md#text-cleaning-phases). The standard predicates stay where
/// they are enough: char.IsAsciiDigit, char.IsDigit (a BMP decimal digit) and char.IsWhiteSpace (the set of regex \s).
/// </summary>
public static class TextCharacters
{
    // ---- Cutting ----

    /// <summary>The first <paramref name="max"/> UTF-16 units of <paramref name="s"/> (all of it when shorter), one fewer where
    /// the cut would split a surrogate pair: a cut text never ends in half a character. Empty when <paramref name="max"/> is 0 or below.</summary>
    public static string Head(string s, int max) =>
        max <= 0 ? "" : s.Length <= max ? s : s[..(char.IsHighSurrogate(s[max - 1]) ? max - 1 : max)];

    // ---- Digits ----

    /// <summary>A full-width digit ０..９ (U+FF10..U+FF19).</summary>
    public static bool IsFullWidthDigit(char c) => c is >= '０' and <= '９';

    /// <summary>A decimal digit of any script, judged on a whole rune (𝟝 U+1D7DD is one). StatedAges.</summary>
    public static bool IsDecimalDigit(Rune r) => Rune.GetUnicodeCategory(r) == UnicodeCategory.DecimalDigitNumber;

    /// <summary>
    /// A decimal digit rune (<see cref="IsDecimalDigit"/>) stands right before or right after text[index..index+length]:
    /// 3٥ and 3𝟝 are one mixed number, so their ASCII part is not read alone. StatedAges.
    /// </summary>
    public static bool TouchesDecimalDigit(string text, int index, int length) =>
        DecimalDigitAt(text.AsSpan(0, index), last: true) || DecimalDigitAt(text.AsSpan(index + length), last: false);

    private static bool DecimalDigitAt(ReadOnlySpan<char> s, bool last) =>
        !s.IsEmpty && (last ? Rune.DecodeLastFromUtf16(s, out var r, out _) : Rune.DecodeFromUtf16(s, out r, out _)) == System.Buffers.OperationStatus.Done
        && IsDecimalDigit(r);

    // ---- Ideographs ----
    // Five ranges, each kept for its users. The news models' tokenizer has a sixth, BERT's, in Infra/Models/BertWordPiece.

    /// <summary>
    /// U+3400..U+9FFF in one UTF-16 unit: CJK Extension A, the Yijing hexagrams between, CJK Unified Ideographs.
    /// CjkText.IsCjk and through it the masked forms, news names, stated ages, address bigrams and Infra's readers.
    /// </summary>
    public static bool IsCjk(char c) => c is >= '㐀' and <= '鿿';

    /// <summary>U+4E00..U+9FFF, CJK Unified Ideographs only (the block of regex \p{IsCJKUnifiedIdeographs}). <see cref="TextFolding.Nfkc"/>'s shortcut.</summary>
    public static bool IsCjkUnified(char c) => c is >= '一' and <= '鿿';

    /// <summary>
    /// A Han ideograph, as a name holds one: CJK Unified Ideographs and Extension A, the compatibility ideographs (some of
    /// which, such as 﨑 U+FA11, stay themselves under NFKC) and the supplementary ideographic planes (Extensions B onwards).
    /// The symbol blocks beside them (Yijing hexagrams U+4DC0..4DFF, radicals, strokes) are not. CjkText.IsHanIdeograph.
    /// </summary>
    public static bool IsHanIdeograph(Rune r) =>
        r.Value is >= 0x3400 and <= 0x4DBF or >= 0x4E00 and <= 0x9FFF or >= 0xF900 and <= 0xFAFF or >= 0x20000 and <= 0x3FFFF;

    /// <summary>
    /// <see cref="IsCjk"/> or a supplementary ideograph U+20000..U+3FFFF; unlike <see cref="IsHanIdeograph"/> it keeps the
    /// hexagrams and leaves out the compatibility ideographs. NameComparison (an ideograph beside a letter mask).
    /// </summary>
    public static bool IsCjkOrSupplementaryIdeograph(Rune r) => (r.IsBmp && IsCjk((char)r.Value)) || r.Value is >= 0x20000 and <= 0x3FFFF;

    /// <summary>
    /// U+3400..U+9FFF, the private use area to the compatibility ideographs U+E000..U+FAFF (造字, bank-defined characters for
    /// names) and U+20000..U+323AF. NameTerms (the retrieval keys of a name).
    /// </summary>
    public static bool IsNameTermIdeograph(Rune r) => r.Value is >= 0x3400 and <= 0x9FFF or >= 0xE000 and <= 0xFAFF or >= 0x20000 and <= 0x323AF;

    // ---- White space ----

    /// <summary>The ideographic space U+3000.</summary>
    public const char IdeographicSpace = '　';

    /// <summary>Space, ideographic space and tab: the blanks inside a line of news. NewsIdentifiers.</summary>
    public const string InlineSpaces = " 　\t";

    /// <summary>
    /// char.IsWhiteSpace or an information separator U+001C..U+001F (which char.IsWhiteSpace leaves out). SecondLook (its
    /// quotes and contexts); every other reader uses char.IsWhiteSpace.
    /// </summary>
    public static bool IsWhiteSpaceOrInformationSeparator(char c) => char.IsWhiteSpace(c) || c is >= '\u001C' and <= '\u001F';

    /// <summary>White space or a control character, judged on a rune. <see cref="TextSpacing.CompactNotes"/>.</summary>
    public static bool IsNotesBlank(Rune r) => Rune.IsWhiteSpace(r) || Rune.IsControl(r);

    /// <summary>A character that occupies no space (category Cf, any plane: zero-width space, joiners, BOM, soft hyphen, bidi marks). <see cref="TextSpacing.CompactNotes"/> deletes it.</summary>
    public static bool IsFormat(Rune r) => Rune.GetUnicodeCategory(r) == UnicodeCategory.Format;

    // ---- Noncharacters ----

    /// <summary>
    /// A noncharacter: U+FDD0..U+FDEF and the last two code points of every plane (U+FFFE, U+FFFF … U+10FFFE, U+10FFFF).
    /// string.Normalize refuses U+FFFE (and a lone surrogate) on the runtime measured; the others normalise to themselves.
    /// <see cref="TextFolding"/> keeps every noncharacter as written, which is what normalising gives where it does not
    /// throw, so the result does not depend on which ones a runtime refuses.
    /// </summary>
    public static bool IsNoncharacter(Rune r) => r.Value is >= 0xFDD0 and <= 0xFDEF || (r.Value & 0xFFFE) == 0xFFFE;

    // ---- Line ends ----

    /// <summary>CR, LF, VT, FF, NEL, LS (U+2028), PS (U+2029). SecondLook.</summary>
    public static bool IsLineBreak(char c) => c is '\r' or '\n' or '\v' or '\f' or NextLine or LineSeparator or ParagraphSeparator;

    private const char NextLine = (char)0x85, LineSeparator = (char)0x2028, ParagraphSeparator = (char)0x2029;

    /// <summary>
    /// LF, VT, FF, NEL, LS, PS: <see cref="IsLineBreak"/> without CR, judged on a rune. <see cref="TextSpacing.CompactNotes"/>
    /// (TxtCaseReader splits the file's lines at every line end but VT first, so no CR reaches it; VT does, inside a line).
    /// </summary>
    public static bool IsNotesLineSeparator(Rune r) => r.Value is 0x0A or 0x0B or 0x0C or 0x85 or 0x2028 or 0x2029;

    // ---- Sentence ends ----
    // Four sets in use, kept apart. The PDF reader's line end (PdfText.SentenceEnd) is a regex of its own that also holds
    // ：, ., … and closing brackets: it tells a wrapped line, not a sentence.

    /// <summary>。！？；. NotesEvents (with cjkEnds).</summary>
    public const string CjkSentenceEnds = "。！？；";

    /// <summary>。！？； and LF. CjkText.Sentences, StageText.SentenceEnds, NewsIdentifiers.</summary>
    public const string CjkSentenceOrLineEnds = CjkSentenceEnds + "\n";

    /// <summary>。！？； and ! ? ; and LF. NewsModelReading, SecondLook (its context), DocumentAgeWords.</summary>
    public const string SentenceOrLineEnds = CjkSentenceEnds + "!?;\n";

    /// <summary>One of <see cref="CjkSentenceEnds"/>.</summary>
    public static bool IsCjkSentenceEnd(char c) => c is '。' or '！' or '？' or '；';

    /// <summary>。！？； or ! ? ; (no line end). OnnxStageClassifier (its sentences, as prep_stage.py), SecondLook (its sentences, with <see cref="IsLineBreak"/>).</summary>
    public static bool IsSentenceEnd(char c) => IsCjkSentenceEnd(c) || c is '!' or '?' or ';';

    /// <summary>One of <see cref="SentenceOrLineEnds"/>.</summary>
    public static bool IsSentenceOrLineEnd(char c) => IsSentenceEnd(c) || c == '\n';

    // ---- Masks ----
    // A source hides a character of a name or an address with a mask. Seven sets in use, kept apart.

    /// <summary>
    /// ○ 〇 ◯ ● ×: a symbol a source writes for a hidden character of a name, whatever stands beside it. 〇 is also the numeral
    /// zero (二〇二五); numerals and dates are read elsewhere, only a name reads it as a mask. The identity key
    /// (NameComparison).
    /// </summary>
    public static bool IsMaskSymbol(char c) => c is '○' or '〇' or '◯' or '●' or '×';

    /// <summary>The mask the masked form writes for every mask: ○.</summary>
    public const char MaskedFormMask = '○';

    /// <summary><see cref="IsMaskSymbol"/>, Ｏ or O. CjkText.MaskedForm (王○○, 王ＯＯ, 王OO are one name).</summary>
    public static bool IsMaskedFormMask(char c) => IsMaskSymbol(c) || c is 'Ｏ' or 'O';

    /// <summary><see cref="IsMaskedFormMask"/>, ＊, *, Ｘ or X. CjkText.IsMasked (a name that hides who it is).</summary>
    public static bool IsHiddenNameMask(char c) => IsMaskedFormMask(c) || c is '＊' or '*' or 'Ｘ' or 'X';

    /// <summary>O, o, X, x (Ｏ ｏ Ｘ ｘ after NFKC): a letter that masks a character when it stands beside an ideograph. NameComparison.</summary>
    public static bool IsLetterMask(char c) => c is 'O' or 'o' or 'X' or 'x';

    /// <summary>?, * or U+FFFD: a character the source could not render (？ and ＊ after NFKC). NameComparison, Romanization.</summary>
    public static bool IsUnrenderable(Rune r) => r.Value is '?' or '*' or 0xFFFD;

    /// <summary>○ ◯: a page name holding one is redacted. PageCandidates.</summary>
    public const string PageNameMasks = "○◯";

    /// <summary>
    /// * ＊ ○ Ｏ O in an ID number (A1○○○○○○○○, A12345ＯＯＯ78). NewsIdentifiers' ID patterns, at the masked positions only
    /// (after the first letter). O is there because the reading fold turns Ｏ into O.
    /// </summary>
    public const string IdNumberMasks = "*＊○ＯO";

    /// <summary>○ Ｏ O 〇 in an address (住屏東縣○○鄉○○路0號). NewsIdentifiers' residence patterns; O as the reading fold writes Ｏ.</summary>
    public const string AddressMasks = "○ＯO〇";

    /// <summary>○ in a name a ruling lists (甲○○). StagePatterns.</summary>
    public const string StageNameMasks = "○";

    // ---- Name separators and hyphens ----

    /// <summary>White space (char.IsWhiteSpace) or a middle dot between the words of a name: · ‧ ・ ･. NameComparison (name tokens), StatedAges.</summary>
    public static bool IsNameSeparator(char c) => char.IsWhiteSpace(c) || c is '·' or '‧' or '・' or '･';

    /// <summary>
    /// · ． ・ ‧ •: a dot that marks a transliterated name in news. NewsDigest.People. Differs from the dots of
    /// <see cref="IsNameSeparator"/>: it holds ． (U+FF0E) and • (U+2022) and not ･ (U+FF65).
    /// </summary>
    public const string NewsNameDots = "·．・‧•";

    /// <summary>Space - , . ·: the word separators of a name's retrieval tokens. NameTerms.</summary>
    public const string NameTermSeparators = " -,.·";

    /// <summary>- ‐ ‑ －: a hyphen that continues a name. StatedAges.</summary>
    public static bool IsNameHyphen(Rune r) => r.Value is '-' or '‐' or '‑' or '－';
}

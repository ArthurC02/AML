using System.Text;
using Aml.Core.Shared;

namespace Aml.Core.Normalization;

public static class CjkText
{
    public static string[] Sentences(string text) => text.Split('。', '！', '？', '\n', '；');

    public static bool IsCjk(char c) => c is >= CjkExtensionAStart and <= CjkUnifiedIdeographsEnd;

    private const char CjkExtensionAStart = '㐀';
    private const char CjkUnifiedIdeographsEnd = '鿿';

    /// <summary>
    /// A Han ideograph, as a name holds one: CJK Unified Ideographs and Extension A, the compatibility ideographs (some of
    /// which, such as 﨑 U+FA11, stay themselves under NFKC) and the supplementary ideographic planes (Extensions B onwards).
    /// The symbol blocks beside them (Yijing hexagrams U+4DC0..4DFF, radicals, strokes) are not.
    /// </summary>
    public static bool IsHanIdeograph(Rune r) =>
        r.Value is >= 0x3400 and <= 0x4DBF or >= 0x4E00 and <= 0x9FFF or >= 0xF900 and <= 0xFAFF or >= 0x20000 and <= 0x3FFFF;

    /// <summary>
    /// A masked name (王○○, 王Ｏ明) with every masking character written ○: sources write the mask as ○, 〇, ◯, Ｏ or O.
    /// A name is masked when it holds an ideograph and every other character is one of those; any other name is returned as is.
    /// </summary>
    public static string MaskedForm(string name) =>
        name.Any(IsCjk) && name.Any(IsMask) && name.All(c => IsCjk(c) || IsMask(c))
            ? string.Concat(name.Select(c => IsMask(c) ? '○' : c)) : name;

    private static bool IsMask(char c) => c is '○' or '〇' or '◯' or 'Ｏ' or 'O';

    /// <summary>
    /// A name that hides who it is: one holding 某 (王某某), or an ideograph name whose other characters are all masks,
    /// those of <see cref="MaskedForm"/> or ＊, *, Ｘ, X (王○明, 王**, 王XX). A Latin name is never masked.
    /// </summary>
    public static bool IsMasked(string name) =>
        name.Contains('某', StringComparison.Ordinal)
        || (name.Any(IsCjk) && name.Any(IsNameMask) && name.All(c => IsCjk(c) || IsNameMask(c)));

    private static bool IsNameMask(char c) => IsMask(c) || c is '＊' or '*' or 'Ｘ' or 'X';

    private const int MaskKeptPrefix = 3;
    private const int MaskKeptSuffix = 2;

    public static string Mask(string value) =>
        value.Length <= MaskKeptPrefix + MaskKeptSuffix
            ? new string('*', value.Length)
            : value[..MaskKeptPrefix] + new string('*', value.Length - MaskKeptPrefix - MaskKeptSuffix) + value[^MaskKeptSuffix..];

    public static string HalfWidth(string s) => TextWidth.HalfWidthDigits(s);
}

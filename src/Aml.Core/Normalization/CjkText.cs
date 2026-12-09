using System.Text;
using Aml.Core.Shared;

namespace Aml.Core.Normalization;

public static class CjkText
{
    private static readonly char[] SentenceEnds = TextCharacters.CjkSentenceOrLineEnds.ToCharArray();

    /// <summary>The text cut at <see cref="TextCharacters.CjkSentenceOrLineEnds"/>.</summary>
    public static string[] Sentences(string text) => text.Split(SentenceEnds);

    /// <inheritdoc cref="TextCharacters.IsCjk"/>
    public static bool IsCjk(char c) => TextCharacters.IsCjk(c);

    /// <summary>A name written with any CJK character: the Chinese-character name row of a comparison, not the other one.</summary>
    public static bool HasCjk(string s) => s.Any(IsCjk);

    /// <inheritdoc cref="TextCharacters.IsHanIdeograph"/>
    public static bool IsHanIdeograph(Rune r) => TextCharacters.IsHanIdeograph(r);

    /// <summary>
    /// A masked name (王○○, 王Ｏ明) with every masking character written ○: sources write the mask as one of
    /// <see cref="TextCharacters.IsMaskedFormMask"/>. A name is masked when it holds an ideograph and every other character is
    /// one of those; any other name is returned as is.
    /// </summary>
    public static string MaskedForm(string name) =>
        name.Any(IsCjk) && name.Any(TextCharacters.IsMaskedFormMask) && name.All(c => IsCjk(c) || TextCharacters.IsMaskedFormMask(c))
            ? string.Concat(name.Select(c => TextCharacters.IsMaskedFormMask(c) ? TextCharacters.MaskedFormMask : c)) : name;

    /// <summary>
    /// A name that hides who it is: one holding 某 (王某某), or an ideograph name whose other characters are all masks
    /// (<see cref="TextCharacters.IsHiddenNameMask"/>: 王○明, 王**, 王XX). A Latin name is never masked.
    /// </summary>
    public static bool IsMasked(string name) =>
        name.Contains('某', StringComparison.Ordinal)
        || (name.Any(IsCjk) && name.Any(TextCharacters.IsHiddenNameMask) && name.All(c => IsCjk(c) || TextCharacters.IsHiddenNameMask(c)));

    private const int MaskKeptPrefix = 3;
    private const int MaskKeptSuffix = 2;

    public static string Mask(string value) =>
        value.Length <= MaskKeptPrefix + MaskKeptSuffix
            ? new string('*', value.Length)
            : value[..MaskKeptPrefix] + new string('*', value.Length - MaskKeptPrefix - MaskKeptSuffix) + value[^MaskKeptSuffix..];

    /// <inheritdoc cref="TextFolding.HalfWidthDigits"/>
    public static string HalfWidth(string s) => TextFolding.HalfWidthDigits(s);
}

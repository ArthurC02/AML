using System.Text;
using Aml.Core.SharedKernel.TextCleaning;

namespace Aml.Core.SharedKernel.Normalization;

public static class CjkText
{
    private static readonly char[] SentenceEnds = TextCharacters.CjkSentenceOrLineEnds.ToCharArray();

    public static string[] Sentences(string text) => text.Split(SentenceEnds);

    /// <inheritdoc cref="TextCharacters.IsCjk"/>
    public static bool IsCjk(char c) => TextCharacters.IsCjk(c);

    public static bool HasCjk(string s) => s.Any(IsCjk);

    /// <inheritdoc cref="TextCharacters.IsHanIdeograph"/>
    public static bool IsHanIdeograph(Rune r) => TextCharacters.IsHanIdeograph(r);

    /// <summary>A masked name (王Ｏ明) with every mask written ○; any other name as is.</summary>
    public static string MaskedForm(string name) =>
        name.Any(IsCjk) && name.Any(TextCharacters.IsMaskedFormMask) && name.All(c => IsCjk(c) || TextCharacters.IsMaskedFormMask(c))
            ? string.Concat(name.Select(c => TextCharacters.IsMaskedFormMask(c) ? TextCharacters.MaskedFormMask : c)) : name;

    /// <summary>王某某, 王○明, 王XX; a Latin name is never masked.</summary>
    public static bool IsMasked(string name) =>
        name.Contains(TextCharacters.WordMask, StringComparison.Ordinal)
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

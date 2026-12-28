using Aml.Core.SharedKernel.TextCleaning;

namespace Aml.Core.SharedKernel.Normalization;

public static class CjkText
{
    private const int MaskKeptPrefix = 3;
    private const int MaskKeptSuffix = 2;

    private static readonly char[] SentenceEnds = TextCharacters.CjkSentenceOrLineEnds.ToCharArray();

    public static string[] Sentences(string text) => text.Split(SentenceEnds);

    public static bool HasCjk(string s) => s.Any(TextCharacters.IsCjk);

    public static string MaskedForm(string name) =>
        HasCjk(name) && name.Any(TextCharacters.IsMaskedFormMask) && name.All(c => TextCharacters.IsCjk(c) || TextCharacters.IsMaskedFormMask(c))
            ? string.Concat(name.Select(c => TextCharacters.IsMaskedFormMask(c) ? TextCharacters.MaskedFormMask : c)) : name;

    public static bool IsMasked(string name) =>
        name.Contains(TextCharacters.WordMask, StringComparison.Ordinal)
        || (HasCjk(name) && name.Any(TextCharacters.IsHiddenNameMask) && name.All(c => TextCharacters.IsCjk(c) || TextCharacters.IsHiddenNameMask(c)));

    public static string Mask(string value) =>
        value.Length <= MaskKeptPrefix + MaskKeptSuffix
            ? new string('*', value.Length)
            : value[..MaskKeptPrefix] + new string('*', value.Length - MaskKeptPrefix - MaskKeptSuffix) + value[^MaskKeptSuffix..];
}

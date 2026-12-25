using System.Text;
using Aml.Core.SharedKernel.TextCleaning;

namespace Aml.Core.SharedKernel.Normalization.NameForms;

internal static class NameMasks
{
    public static string Marked(string name) => string.Create(name.Length, name, static (marked, written) =>
    {
        for (var i = 0; i < marked.Length; i++) marked[i] = IsMaskAt(written, i) ? NameComparison.UnknownCharacter : written[i];
    });

    private static bool IsMaskAt(string name, int at) =>
        TextCharacters.IsMaskSymbol(name[at]) || (TextCharacters.IsLetterMask(name[at]) && StandsForIdeograph(name, at));

    private static bool StandsForIdeograph(string name, int letterMask)
    {
        var before = LastRune(name.AsSpan(0, letterMask).TrimEnd(TextCharacters.LetterMasks));
        var after = FirstRune(name.AsSpan(letterMask + 1).TrimStart(TextCharacters.LetterMasks));
        return (IsIdeographOrMask(before) && !IsLatinLetter(after)) || (IsIdeographOrMask(after) && !IsLatinLetter(before));
    }

    private static Rune? LastRune(ReadOnlySpan<char> s)
    {
        Rune.DecodeLastFromUtf16(s, out var r, out _);
        return s.IsEmpty ? null : r;
    }

    private static Rune? FirstRune(ReadOnlySpan<char> s)
    {
        Rune.DecodeFromUtf16(s, out var r, out _);
        return s.IsEmpty ? null : r;
    }

    private static bool IsIdeographOrMask(Rune? neighbour) =>
        neighbour is { } r && (TextCharacters.IsCjkOrSupplementaryIdeograph(r) || TextCharacters.IsUnrenderable(r) || (r.IsBmp && TextCharacters.IsMaskSymbol((char)r.Value)));

    private static bool IsLatinLetter(Rune? neighbour) => neighbour is { } r && Rune.IsLetter(r) && r.Value is < 'ɐ' or >= 'Ḁ' and <= 'ỿ';
}

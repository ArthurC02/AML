using System.Buffers;
using System.Text;

namespace Aml.Core.SharedKernel.TextCleaning;

public static class TextFolding
{
    private const int FullWidthOffset = 0xFEE0;
    private const char CompatibilityIdeographsStart = (char)0xF900, CompatibilityIdeographsEnd = (char)0xFAFF;

    private static readonly SearchValues<char> FullWidthLettersAndDigits =
        SearchValues.Create([.. Enumerable.Range('０', 10).Concat(Enumerable.Range('Ａ', 26)).Concat(Enumerable.Range('ａ', 26)).Select(c => (char)c)]);

    private static readonly char[] CompatibilityIdeographs = [.. Enumerable.Range(CompatibilityIdeographsStart, CompatibilityIdeographsEnd - CompatibilityIdeographsStart + 1)
        .Select(c => ((char)c).ToString().Normalize(NormalizationForm.FormKC) is { Length: 1 } n ? n[0] : (char)c)];

    public static string HalfWidthDigits(string s) => s.AsSpan().IndexOfAnyInRange('０', '９') < 0 ? s : Map(s, c => TextCharacters.IsFullWidthDigit(c) ? (char)(c - FullWidthOffset) : c);

    public static string ForReading(string s)
    {
        var first = FirstReadingFold(s);
        if (first < 0) return s;
        return string.Create(s.Length, (s, first), static (span, x) =>
        {
            x.s.AsSpan().CopyTo(span);
            for (var i = x.first; i < span.Length; i++) span[i] = ReadingFold(span[i]);
        });
    }

    private static int FirstReadingFold(string s)
    {
        var letter = s.AsSpan().IndexOfAny(FullWidthLettersAndDigits);
        var end = letter < 0 ? s.Length : letter;
        var at = NextCompatibilityIdeograph(s, 0, end);
        while (at >= 0 && ReadingFold(s[at]) == s[at]) at = NextCompatibilityIdeograph(s, at + 1, end);
        return at < 0 ? letter : at;
    }

    private static int NextCompatibilityIdeograph(string s, int from, int end)
    {
        var at = s.AsSpan(from, end - from).IndexOfAnyInRange(CompatibilityIdeographsStart, CompatibilityIdeographsEnd);
        return at < 0 ? -1 : at + from;
    }

    private static char ReadingFold(char c)
    {
        if (c is (>= 'Ａ' and <= 'Ｚ') or (>= 'ａ' and <= 'ｚ') || TextCharacters.IsFullWidthDigit(c)) return (char)(c - FullWidthOffset);
        return c is >= CompatibilityIdeographsStart and <= CompatibilityIdeographsEnd ? CompatibilityIdeographs[c - CompatibilityIdeographsStart] : c;
    }

    public static string HalfWidthAscii(string s) => Map(s, c => IsFullWidthAscii(c) ? (char)(c - FullWidthOffset) : c);

    [System.Diagnostics.CodeAnalysis.SuppressMessage("Major Code Smell", "S3358", Justification = "Runs per character: a named helper and a switch both measured over 3 % slower")]
    public static string HalfWidthAsciiAndSpace(string s) =>
        Map(s, c => IsFullWidthAscii(c) ? (char)(c - FullWidthOffset) : c == TextCharacters.IdeographicSpace ? ' ' : c);

    public static string Nfkc(string s) => IsNormalizationInvariant(s) ? s : Normalize(s, NormalizationForm.FormKC);

    public static bool IsNormalizationInvariant(string s)
    {
        var i = 0;
        while (i < s.Length && (char.IsAscii(s[i]) || TextCharacters.IsCjkUnified(s[i]))) i++;
        return i == s.Length;
    }

    public static string NfkcKeepingLength(string text, bool lowerAsciiLetters = false)
    {
        var folded = new StringBuilder(text.Length);
        int length;
        for (var i = 0; i < text.Length; i += length)
        {
            length = TextCharacters.RuneLengthAt(text, i);
            folded.Append(NfkcOfSameLength(text.Substring(i, length), lowerAsciiLetters));
        }
        return folded.ToString();
    }

    private static string NfkcOfSameLength(string character, bool lowerAsciiLetters)
    {
        var folded = IsNormalizable(character, 0, out _) ? character.Normalize(NormalizationForm.FormKC) : character;
        var kept = folded.Length == character.Length ? folded : character;
        return lowerAsciiLetters && kept is [>= 'A' and <= 'Z'] ? kept.ToLowerInvariant() : kept;
    }

    private static bool IsNormalizable(string s, int i, out int used) =>
        Rune.DecodeFromUtf16(s.AsSpan(i), out var rune, out used) == OperationStatus.Done && !TextCharacters.IsNoncharacter(rune);

    public static string Nfd(string s) => Normalize(s, NormalizationForm.FormD);

    public static string Nfc(string s) => Normalize(s, NormalizationForm.FormC);

    private static string Normalize(string s, NormalizationForm form)
    {
        StringBuilder? b = null;
        var start = 0;
        var (at, used) = NextUnnormalizable(s, 0);
        while (at >= 0)
        {
            b ??= new StringBuilder(s.Length);
            b.Append(s[start..at].Normalize(form)).Append(s, at, used);
            start = at + used;
            (at, used) = NextUnnormalizable(s, start);
        }
        return b is null ? s.Normalize(form) : b.Append(s[start..].Normalize(form)).ToString();
    }

    private static (int At, int Used) NextUnnormalizable(string s, int from)
    {
        var used = 0;
        while (from < s.Length && IsNormalizable(s, from, out used)) from += used;
        return from < s.Length ? (from, used) : (-1, 0);
    }

    private static bool IsFullWidthAscii(char c) => c is >= '！' and <= '～';

    private static string Map(string s, Func<char, char> map) =>
        string.Create(s.Length, (s, map), static (span, x) =>
        {
            for (var i = 0; i < span.Length; i++) span[i] = x.map(x.s[i]);
        });
}

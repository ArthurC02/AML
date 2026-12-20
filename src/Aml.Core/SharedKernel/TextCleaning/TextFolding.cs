using System.Buffers;
using System.Text;

namespace Aml.Core.SharedKernel.TextCleaning;

/// <summary>
/// ForReading, HalfWidth* and NfkcKeepingLength keep length, so a folded offset is the stored offset; Nfkc, Nfd and Nfc
/// may change it (extraction-and-normalization.md#text-cleaning).
/// </summary>
public static class TextFolding
{
    /// <summary>Keeps length; the same string when there is no full-width digit.</summary>
    public static string HalfWidthDigits(string s) => s.AsSpan().IndexOfAnyInRange('０', '９') < 0 ? s : Map(s, c => TextCharacters.IsFullWidthDigit(c) ? (char)(c - FullWidthOffset) : c);

    /// <summary>
    /// Keeps length, idempotent. Every reader that searches names folds its text and names with it at its entry, so they
    /// meet in one form whoever calls the reader.
    /// </summary>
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

    // Vectorised: a compatibility ideograph that maps to itself is passed over.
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

    // The exact set: a range over the whole full-width block would stop at ，：；？ in every Chinese sentence.
    private static readonly SearchValues<char> FullWidthLettersAndDigits =
        SearchValues.Create([.. Enumerable.Range('０', 10).Concat(Enumerable.Range('Ａ', 26)).Concat(Enumerable.Range('ａ', 26)).Select(c => (char)c)]);

    private static char ReadingFold(char c) =>
        c is (>= 'Ａ' and <= 'Ｚ') or (>= 'ａ' and <= 'ｚ') || TextCharacters.IsFullWidthDigit(c) ? (char)(c - FullWidthOffset)
        : c is >= CompatibilityIdeographsStart and <= CompatibilityIdeographsEnd ? CompatibilityIdeographs[c - CompatibilityIdeographsStart]
        : c;

    private const char CompatibilityIdeographsStart = (char)0xF900, CompatibilityIdeographsEnd = (char)0xFAFF;

    private static readonly char[] CompatibilityIdeographs = [.. Enumerable.Range(CompatibilityIdeographsStart, CompatibilityIdeographsEnd - CompatibilityIdeographsStart + 1)
        .Select(c => ((char)c).ToString().Normalize(NormalizationForm.FormKC) is { Length: 1 } n ? n[0] : (char)c)];

    public static string HalfWidthAscii(string s) => Map(s, c => IsFullWidthAscii(c) ? (char)(c - FullWidthOffset) : c);

    public static string HalfWidthAsciiAndSpace(string s) =>
        Map(s, c => IsFullWidthAscii(c) ? (char)(c - FullWidthOffset) : c == TextCharacters.IdeographicSpace ? ' ' : c);

    /// <summary>Skipped for ASCII and CJK Unified Ideographs only, which no form changes. May change length (㈱ → (株)).</summary>
    public static string Nfkc(string s) => IsNormalizationInvariant(s) ? s : Normalize(s, NormalizationForm.FormKC);

    public static bool IsNormalizationInvariant(string s)
    {
        var i = 0;
        while (i < s.Length && (char.IsAscii(s[i]) || TextCharacters.IsCjkUnified(s[i]))) i++;
        return i == s.Length;
    }

    /// <summary>As the news models' training data was prepared; <paramref name="lowerAsciiLetters"/> lowers a one-letter result only.</summary>
    public static string NfkcKeepingLength(string text, bool lowerAsciiLetters = false)
    {
        var b = new StringBuilder(text.Length);
        for (var i = 0; i < text.Length;)
        {
            var valid = IsNormalizable(text, i, out var used);
            AppendKeepingLength(b, text.Substring(i, used), valid, lowerAsciiLetters);
            i += used;
        }
        return b.ToString();
    }

    // A rune whose form changes its length is kept as written.
    private static void AppendKeepingLength(StringBuilder b, string s, bool valid, bool lowerAsciiLetters)
    {
        var n = valid ? s.Normalize(NormalizationForm.FormKC) : s;
        var value = n.Length == s.Length ? n : s;
        if (lowerAsciiLetters && value.Length == 1 && value[0] is >= 'A' and <= 'Z') b.Append((char)(value[0] + ('a' - 'A')));
        else b.Append(value);
    }

    private static bool IsNormalizable(string s, int i, out int used) =>
        Rune.DecodeFromUtf16(s.AsSpan(i), out var rune, out used) == OperationStatus.Done && !TextCharacters.IsNoncharacter(rune);

    public static string Nfd(string s) => Normalize(s, NormalizationForm.FormD);

    public static string Nfc(string s) => Normalize(s, NormalizationForm.FormC);

    // string.Normalize refuses a lone surrogate and U+FFFE: each lone surrogate and noncharacter is kept as written and the
    // text on either side normalized on its own (a noncharacter is a starter: nothing composes across it).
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

    // The next lone surrogate or noncharacter at or after from, and its length; -1 when there is none.
    private static (int At, int Used) NextUnnormalizable(string s, int from)
    {
        var used = 0;
        while (from < s.Length && IsNormalizable(s, from, out used)) from += used;
        return from < s.Length ? (from, used) : (-1, 0);
    }

    private const int FullWidthOffset = 0xFEE0;

    private static bool IsFullWidthAscii(char c) => c is >= '！' and <= '～';

    private static string Map(string s, Func<char, char> map) =>
        string.Create(s.Length, (s, map), static (span, x) =>
        {
            for (var i = 0; i < span.Length; i++) span[i] = x.map(x.s[i]);
        });
}

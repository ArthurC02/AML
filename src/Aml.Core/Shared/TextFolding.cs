using System.Buffers;
using System.Text;

namespace Aml.Core.Shared;

/// <summary>
/// Text cleaning, the width and Unicode-form operations (extraction-and-normalization.md#text-cleaning). Each folds a
/// different set of characters for its users; the sets differ today and are kept apart (<see cref="TextCharacters"/>).
/// </summary>
public static class TextFolding
{
    /// <summary>
    /// Full-width digits ０..９ to 0..9; nothing else. Keeps length. CjkText.HalfWidth: addresses, address comparison, birth
    /// dates in news and the minor-age cue, news identifiers, profile keys and file names, row numbers, dates in web pages.
    /// Returns the same string when there is no full-width digit.
    /// </summary>
    public static string HalfWidthDigits(string s) => s.AsSpan().IndexOfAnyInRange('０', '９') < 0 ? s : Map(s, c => TextCharacters.IsFullWidthDigit(c) ? (char)(c - FullWidthOffset) : c);

    /// <summary>
    /// The reading fold: full-width letters Ａ..Ｚ ａ..ｚ and digits ０..９ to ASCII, and every CJK compatibility ideograph
    /// U+F900..U+FAFF whose NFKC is one BMP character to that character (U+F967 → 不); a compatibility ideograph whose NFKC
    /// is a supplementary character or itself stays. Nothing else: full-width punctuation, U+3000 and circled numbers stay.
    /// Keeps length, so an offset into the folded text is the same offset into the text as stored; idempotent; returns the
    /// same string when nothing changes. Attached news and received page text as the rules read them (TxtCaseReader,
    /// PageReadings, PageCandidates.News), and the text and names at the entry of every reader that searches names in it,
    /// so a name and the text meet in one form whoever calls the reader.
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

    // The first character the reading fold changes, or -1, by vectorised search: every full-width letter or digit changes;
    // a compatibility ideograph that maps to itself is passed over.
    private static int FirstReadingFold(string s)
    {
        var letter = s.AsSpan().IndexOfAny(FullWidthLettersAndDigits);
        var end = letter < 0 ? s.Length : letter;
        for (var from = 0; ;)
        {
            var at = s.AsSpan(from, end - from).IndexOfAnyInRange(CompatibilityIdeographsStart, CompatibilityIdeographsEnd);
            if (at < 0) return letter;
            at += from;
            if (ReadingFold(s[at]) != s[at]) return at;
            from = at + 1;
        }
    }

    // The exact set: a range over the whole full-width block would stop at ，：；？ in every Chinese sentence.
    private static readonly SearchValues<char> FullWidthLettersAndDigits =
        SearchValues.Create([.. Enumerable.Range('０', 10).Concat(Enumerable.Range('Ａ', 26)).Concat(Enumerable.Range('ａ', 26)).Select(c => (char)c)]);

    private static char ReadingFold(char c) =>
        c is (>= 'Ａ' and <= 'Ｚ') or (>= 'ａ' and <= 'ｚ') || TextCharacters.IsFullWidthDigit(c) ? (char)(c - FullWidthOffset)
        : c is >= CompatibilityIdeographsStart and <= CompatibilityIdeographsEnd ? CompatibilityIdeographs[c - CompatibilityIdeographsStart]
        : c;

    private const char CompatibilityIdeographsStart = (char)0xF900, CompatibilityIdeographsEnd = (char)0xFAFF;

    // Each compatibility ideograph's NFKC when that is one BMP character, else the character itself.
    private static readonly char[] CompatibilityIdeographs = [.. Enumerable.Range(CompatibilityIdeographsStart, CompatibilityIdeographsEnd - CompatibilityIdeographsStart + 1)
        .Select(c => ((char)c).ToString().Normalize(NormalizationForm.FormKC) is { Length: 1 } n ? n[0] : (char)c)];

    /// <summary>The whole full-width ASCII block U+FF01..U+FF5E to U+0021..U+007E; not U+3000. Keeps length. DocumentNumbers.ComparableKey.</summary>
    public static string HalfWidthAscii(string s) => Map(s, c => IsFullWidthAscii(c) ? (char)(c - FullWidthOffset) : c);

    /// <summary><see cref="HalfWidthAscii"/>, and the ideographic space U+3000 to a space. Keeps length. PartialDate.</summary>
    public static string HalfWidthAsciiAndSpace(string s) =>
        Map(s, c => IsFullWidthAscii(c) ? (char)(c - FullWidthOffset) : c == TextCharacters.IdeographicSpace ? ' ' : c);

    /// <summary>
    /// NFKC, skipped for a string made only of ASCII and CJK Unified Ideographs (U+4E00 to U+9FFF): none of those decompose or
    /// compose under any normalization form, so the string is already normalized, and Normalize would still copy it. May change
    /// length (㈱ → (株), ﬁ → fi). NameComparison (every name key and name token), SourceValues (placeholders, gender, countries),
    /// Countries.
    /// </summary>
    public static string Nfkc(string s) => IsNormalizationInvariant(s) ? s : Normalize(s, NormalizationForm.FormKC);

    /// <summary>The string holds only ASCII and CJK Unified Ideographs, so no normalization form changes it.</summary>
    public static bool IsNormalizationInvariant(string s)
    {
        foreach (var c in s)
            if (!char.IsAscii(c) && !TextCharacters.IsCjkUnified(c)) return false;
        return true;
    }

    /// <summary>
    /// NFKC per character (per rune) where it stays the same length, so offsets stay valid (as the news models' training data
    /// was prepared); a character whose NFKC is longer or shorter is kept as written. With <paramref name="lowerAsciiLetters"/>,
    /// a result that is one ASCII capital letter is lowered (a two-letter result such as 🅏 → WC is not). Keeps length.
    /// A lone surrogate or a noncharacter (<see cref="TextCharacters.IsNoncharacter"/>) is kept as written: string.Normalize
    /// refuses a lone surrogate and U+FFFE, and leaves the other noncharacters as they are. OnnxNewsModel.Normalize (the input of the news models and the stage classifier).
    /// </summary>
    public static string NfkcKeepingLength(string text, bool lowerAsciiLetters = false)
    {
        var b = new StringBuilder(text.Length);
        for (var i = 0; i < text.Length;)
        {
            var valid = Rune.DecodeFromUtf16(text.AsSpan(i), out var rune, out var used) == OperationStatus.Done && !TextCharacters.IsNoncharacter(rune);
            var s = text.Substring(i, used);
            i += used;
            var n = valid ? s.Normalize(NormalizationForm.FormKC) : s;
            var value = n.Length == s.Length ? n : s;
            if (lowerAsciiLetters && value.Length == 1 && value[0] is >= 'A' and <= 'Z') b.Append((char)(value[0] + ('a' - 'A')));
            else b.Append(value);
        }
        return b.ToString();
    }

    /// <summary>Canonical decomposition (NFD). May change length. NameComparison (folding diacritics).</summary>
    public static string Nfd(string s) => Normalize(s, NormalizationForm.FormD);

    /// <summary>Canonical composition (NFC). May change length. NameComparison (a kana with its voicing mark, composed again).</summary>
    public static string Nfc(string s) => Normalize(s, NormalizationForm.FormC);

    // string.Normalize refuses a lone surrogate and U+FFFE (ArgumentException) and leaves the other noncharacters as they
    // are. Every lone surrogate and noncharacter is kept as written, whichever ones a runtime refuses, and the text on either
    // side of it is normalized on its own (a noncharacter is a starter: nothing composes across it either way).
    private static string Normalize(string s, NormalizationForm form)
    {
        StringBuilder? b = null;
        var start = 0;
        for (var i = 0; i < s.Length;)
        {
            var valid = Rune.DecodeFromUtf16(s.AsSpan(i), out var rune, out var used) == OperationStatus.Done && !TextCharacters.IsNoncharacter(rune);
            if (!valid)
            {
                b ??= new StringBuilder(s.Length);
                b.Append(s[start..i].Normalize(form)).Append(s, i, used);
                start = i + used;
            }
            i += used;
        }
        return b is null ? s.Normalize(form) : b.Append(s[start..].Normalize(form)).ToString();
    }

    private const int FullWidthOffset = 0xFEE0;

    private static bool IsFullWidthAscii(char c) => c is >= '！' and <= '～';

    private static string Map(string s, Func<char, char> map) =>
        string.Create(s.Length, (s, map), static (span, x) =>
        {
            for (var i = 0; i < span.Length; i++) span[i] = x.map(x.s[i]);
        });
}

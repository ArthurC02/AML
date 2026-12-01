namespace Aml.Core.Normalization;

internal static class DocumentNumbers
{
    internal const int MinComparableLength = 4;

    internal static string Key(string n) => NameComparison.NameKey(CjkText.HalfWidth(n));

    /// <summary>
    /// The number's key when it can stand for one document: not blank or a placeholder, a key of at least
    /// <see cref="MinComparableLength"/> characters, not one repeated character; null otherwise.
    /// </summary>
    internal static string? ComparableKey(string? n)
    {
        if (string.IsNullOrWhiteSpace(n) || SourceValues.IsPlaceholder(n)) return null;
        var key = Key(n);
        return key.Length < MinComparableLength || key.Distinct().Count() == 1 ? null : key;
    }

    /// <summary>
    /// The number holds a mark that is not a letter, a digit or a separator (white space, a dash, '.', '/', a bracket around a check digit): a masked or
    /// partly unknown number (*, ?, ●, #, ×, U+FFFD …) whose key would drop or blur the hidden characters.
    /// </summary>
    internal static bool HasMask(string n) =>
        CjkText.HalfWidth(n).Normalize(System.Text.NormalizationForm.FormKC).EnumerateRunes().Any(r =>
            !System.Text.Rune.IsLetterOrDigit(r) && !System.Text.Rune.IsWhiteSpace(r) && r.Value is not ('.' or '/' or '(' or ')')
            && System.Text.Rune.GetUnicodeCategory(r) != System.Globalization.UnicodeCategory.DashPunctuation);
}

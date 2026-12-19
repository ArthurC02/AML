using Aml.Core.SharedKernel;
using Aml.Core.SharedKernel.Normalization;

namespace Aml.Core.PublicTextReading.NamedPersons;

/// <summary>Which of a Profile's name forms an age is searched by, and how: identity-adjudication.md#age-stated-in-a-source.</summary>
internal static class SearchedNameForms
{
    /// <summary>A form a stated value may conclude by: 文華 sits inside 張文華, so a CJK one needs three characters.</summary>
    internal static bool IsFullForm(string name) =>
        TextFolding.ForReading(name) is var n && (IsCjkName(n) ? n.Count(CjkText.IsCjk) >= MinFullCjkForm && !NativeNameForms.NamesNobody(n) : !NameComparison.HasMask(n));

    // CJK text has no word boundaries.
    internal static bool IsCjkName(string name) => name.Any(CjkText.IsCjk);

    private const int MinFullCjkForm = 3;

    // Any name but ideographs and uncased characters may match under case equivalences an ordinal search misses (İ, ß).
    internal static bool CanAppearIn(string sentence, string name) =>
        !name.All(HasNoCaseEquivalent) || sentence.Contains(name, StringComparison.Ordinal);

    private static StringComparison Comparison(string name) => name.All(HasNoCaseEquivalent) ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase;

    /// <summary>Where the name starts in the text, left to right, each occurrence after the end of the one before.</summary>
    internal static IEnumerable<int> Occurrences(string text, string name)
    {
        var how = Comparison(name);
        for (var at = text.IndexOf(name, how); at >= 0; at = text.IndexOf(name, at + name.Length, how)) yield return at;
    }

    internal static bool HasNoCaseEquivalent(char c) =>
        CjkText.IsCjk(c) || (!char.IsLetter(c) && char.ToUpperInvariant(c) == c && char.ToLowerInvariant(c) == c);
}

using Aml.Core.SharedKernel.Normalization;
using Aml.Core.SharedKernel.Normalization.NameForms;
using Aml.Core.SharedKernel.TextCleaning;

namespace Aml.Core.PublicTextReading.NamedPersons;

/// <summary>Which of a Profile's name forms an age is searched by, and how: identity-adjudication.md#age-stated-in-a-source.</summary>
internal static class SearchedNameForms
{
    /// <summary>A form a stated value may conclude by: 文華 sits inside 張文華, so a CJK one needs three characters, any other two words of two different letters (not J. Smith).</summary>
    internal static bool IsFullForm(string name) =>
        TextFolding.ForReading(name) is var n && (IsCjkName(n) ? n.Count(CjkText.IsCjk) >= MinFullCjkForm && !NativeNameForms.NamesNobody(n) : !NameComparison.HasMask(n) && n.Split().Count(IsFullWord) >= 2);

    private static bool IsFullWord(string word) => word.Where(char.IsLetter).Select(char.ToUpperInvariant).Distinct().Count() >= 2;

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

    // Each occurrence is judged alone (a non-mention silences nothing); overlapping mentions: the longer, or both if as long.
    internal static List<(int Start, int End)> Mentions(string text, IEnumerable<string> names)
    {
        var mentions = names.Where(n => n.Length > 0).SelectMany(n => Occurrences(text, n).Select(at => (Start: at, End: at + n.Length))).Distinct()
            .Where(o => IsMention(text, o.Start, o.End));
        var held = new int[text.Length];
        var kept = mentions.OrderByDescending(o => o.End - o.Start).Where(o => Holds(held, o.Start, o.End)).ToList();
        return [.. kept.OrderBy(o => o.Start)];
    }

    private static bool Holds(int[] held, int start, int end)
    {
        if (held.AsSpan(start, end - start).ContainsAnyInRange(end - start + 1, int.MaxValue)) return false;
        held.AsSpan(start, end - start).Fill(end - start);
        return true;
    }

    /// <summary>Takes the place for an occurrence when no longer one took any of it.</summary>
    internal static bool Claims(bool[] covered, int start, int length)
    {
        if (covered.AsSpan(start, length).Contains(true)) return false;
        covered.AsSpan(start, length).Fill(true);
        return true;
    }

    // No mention: a Latin form inside a Latin word (ou in about; 被告John stays one), or one lower-case word (more, he).
    internal static bool IsMention(string text, int start, int end) =>
        !(IsLatin(text[start]) && start > 0 && IsLatin(text[start - 1]))
        && !(IsLatin(text[end - 1]) && end < text.Length && IsLatin(text[end]))
        && !text[start..end].All(char.IsLower);

    private static bool IsLatin(char c) => char.IsLetter(c) && (c <= LastLatin || c is >= LatinAdditional and <= LastLatinAdditional);

    private const char LastLatin = 'ɏ', LatinAdditional = 'Ḁ', LastLatinAdditional = 'ỿ';

    internal static bool HasNoCaseEquivalent(char c) =>
        CjkText.IsCjk(c) || (!char.IsLetter(c) && char.ToUpperInvariant(c) == c && char.ToLowerInvariant(c) == c);
}

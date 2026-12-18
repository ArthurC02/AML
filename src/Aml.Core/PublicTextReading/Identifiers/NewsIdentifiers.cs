using System.Text.RegularExpressions;
using Aml.Core.PublicTextReading.NamedPersons;
using Aml.Core.SharedKernel;
using Aml.Core.SharedKernel.Normalization;

namespace Aml.Core.PublicTextReading.Identifiers;

/// <summary>Restates what is written next to a name and decides nothing (watchlist-and-adverse-information.md#news-digest).</summary>
public static partial class NewsIdentifiers
{
    private const int MaxForms = 20, MaxPerForm = 200, MaxBefore = 24;

    /// <param name="wholeMentions">Not where a form may end another person's name (歐陽張文華): for a value that may conclude.</param>
    /// <param name="bounded">Called when a bound stops the read, so something next to a name may go unread.</param>
    public static IReadOnlyList<NewsIdentifier> Read(string text, IEnumerable<string> forms, bool wholeWords = false, bool wholeMentions = false, Action? bounded = null)
    {
        // The reading fold: every value below is cut from this text, so its digits are already ASCII.
        text = TextFolding.ForReading(text);
        var found = new CollectedIdentifiers(bounded);
        var distinct = forms.Where(f => f.Length >= 2).Select(TextFolding.ForReading).Distinct(StringComparer.Ordinal).ToList();
        if (distinct.Count > MaxForms) bounded?.Invoke();
        foreach (var form in distinct.Take(MaxForms)) ReadForm(text, form, wholeWords, wholeMentions, found, bounded);
        return found.Items;
    }

    private static void ReadForm(string text, string form, bool wholeWords, bool wholeMentions, CollectedIdentifiers found, Action? bounded)
    {
        if (text.Contains(form, StringComparison.Ordinal) && AnonymisedGender().Match(form) is { Success: true } g) found.Add(NewsIdentifierKind.Gender, g.Groups["g"].Value);
        var at = 0;
        var asWord = wholeWords && !form.Any(CjkText.IsCjk);
        for (var n = 0; n < MaxPerForm && !found.Full && (at = text.IndexOf(form, at, StringComparison.Ordinal)) >= 0; n++, at += form.Length)
            ReadMention(text, at, form.Length, asWord, wholeMentions, found, bounded);
        if (at >= 0 && text.IndexOf(form, at, StringComparison.Ordinal) >= 0) bounded?.Invoke();
    }

    private static void ReadMention(string text, int at, int length, bool asWord, bool wholeMentions, CollectedIdentifiers found, Action? bounded)
    {
        var end = at + length;
        if (asWord && (InWord(text, at - 1) || InWord(text, end))) return;
        if (wholeMentions && !WholeMentions.IsWholeMention(text, at, end)) return;
        IdentifiersAfterName.After(text, end, found, bounded);
        JudgmentPartyLines.PartyLines(text, end, found);
        IdentifiersBeforeName.Before(text[Math.Max(0, at - MaxBefore)..at], found);
        EngagedOccupation.Engaged(text, end, found);
    }

    private static bool InWord(string text, int i) =>
        i >= 0 && i < text.Length && (char.IsLetterOrDigit(text[i]) || text[i] is '-' or '\'' or '’' || char.GetUnicodeCategory(text[i]) == System.Globalization.UnicodeCategory.NonSpacingMark);

    [GeneratedRegex(@"^(?:[\p{IsCJKUnifiedIdeographs}A-Za-zＡ-Ｚ](?<g>[男女])|\p{IsCJKUnifiedIdeographs}{1,2}姓(?<g>[男女])\p{IsCJKUnifiedIdeographs}?)$")]
    private static partial Regex AnonymisedGender();
}

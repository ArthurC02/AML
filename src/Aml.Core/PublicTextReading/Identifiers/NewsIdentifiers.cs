using System.Text.RegularExpressions;
using Aml.Core.PublicTextReading.NamedPersons;
using Aml.Core.SharedKernel.Normalization;
using Aml.Core.SharedKernel.TextCleaning;

namespace Aml.Core.PublicTextReading.Identifiers;

/// <summary>Restates what is written next to a name and decides nothing (watchlist-and-adverse-information.md#news-digest).</summary>
public static partial class NewsIdentifiers
{
    private const int MaxForms = 20, MaxPerForm = 200, MaxBefore = 24;

    /// <param name="wholeMentions">Not where a form may end another person's name (歐陽張文華): for a value that may conclude.</param>
    /// <param name="bounded">Called when a bound stops the read, so something next to a name may go unread.</param>
    public static IReadOnlyList<NewsIdentifier> Read(string text, IEnumerable<string> forms, bool wholeWords = false, bool wholeMentions = false, Action? bounded = null,
        IEnumerable<string>? among = null)
    {
        // The reading fold: every value below is cut from this text, so its digits are already ASCII.
        text = TextFolding.ForReading(text);
        var found = new CollectedIdentifiers(bounded);
        var distinct = Distinct(forms);
        if (distinct.Count > MaxForms) bounded?.Invoke();
        var mentions = SearchedNameForms.Mentions(text, among is null ? distinct.Take(MaxForms) : Distinct(among)).ToHashSet();
        foreach (var form in distinct.Take(MaxForms)) ReadForm(text, form, mentions, wholeWords, wholeMentions, found, bounded);
        return found.Items;
    }

    private static List<string> Distinct(IEnumerable<string> forms) =>
        [.. forms.Where(f => f.Length >= 2).Select(TextFolding.ForReading).Distinct(StringComparer.OrdinalIgnoreCase)];

    private static void ReadForm(string text, string form, HashSet<(int Start, int End)> mentionsOfAll, bool wholeWords, bool wholeMentions, CollectedIdentifiers found, Action? bounded)
    {
        var asWord = wholeWords && !form.Any(CjkText.IsCjk);
        var mentions = SearchedNameForms.Occurrences(text, form).Select(at => (Start: at, End: at + form.Length)).Where(mentionsOfAll.Contains).Take(MaxPerForm + 1).ToList();
        if (mentions.Count > 0 && AnonymisedGender().Match(form) is { Success: true } g) found.Add(NewsIdentifierKind.Gender, g.Groups["g"].Value);
        var read = 0;
        for (; read < Math.Min(MaxPerForm, mentions.Count) && !found.Full; read++) ReadMention(text, mentions[read].Start, mentions[read].End, asWord, wholeMentions, found, bounded);
        if (read < mentions.Count) bounded?.Invoke();
    }

    private static void ReadMention(string text, int at, int end, bool asWord, bool wholeMentions, CollectedIdentifiers found, Action? bounded)
    {
        if (asWord && (InWord(text, at - 1) || InWord(text, end))) return;
        if ((asWord || wholeMentions) && !WholeMentions.IsWholeMention(text, at, end)) return;
        var (from, after) = (at > 0 && Opens.Contains(text[at - 1], StringComparison.Ordinal) ? at - 1 : at, end < text.Length && Closes.Contains(text[end], StringComparison.Ordinal) ? end + 1 : end);
        IdentifiersAfterName.After(text, after, found, bounded);
        JudgmentPartyLines.PartyLines(text, after, found);
        IdentifiersBeforeName.Before(text[Math.Max(0, from - MaxBefore)..from], found);
        EngagedOccupation.Engaged(text, after, found);
    }

    private const string Opens = "「『“‘'\"＇＂", Closes = "」』”’'\"＇＂";

    private static bool InWord(string text, int i) =>
        i >= 0 && i < text.Length && char.IsLetterOrDigit(text[i]);

    [GeneratedRegex(@"^(?:[\p{IsCJKUnifiedIdeographs}A-Za-zＡ-Ｚ](?<g>[男女])|\p{IsCJKUnifiedIdeographs}{1,2}姓(?<g>[男女])\p{IsCJKUnifiedIdeographs}?)$")]
    private static partial Regex AnonymisedGender();
}

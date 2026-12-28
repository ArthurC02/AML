using System.Text.RegularExpressions;
using Aml.Core.PublicTextReading.NamedPersons;
using Aml.Core.SharedKernel.Normalization;
using Aml.Core.SharedKernel.TextCleaning;

namespace Aml.Core.PublicTextReading.Identifiers;

public static partial class NewsIdentifiers
{
    private const int MaxForms = 20, MaxPerForm = 200, MaxBefore = 24;

    public static IReadOnlyList<NewsIdentifier> Read(string text, IEnumerable<string> forms, Action? bounded = null)
    {
        var distinct = Distinct(forms);
        if (distinct.Count > MaxForms) bounded?.Invoke();
        return new MentionReader(TextFolding.ForReading(text), new(bounded), wholeOnly: false).Read(distinct, distinct.Take(MaxForms));
    }

    public static IReadOnlyList<NewsIdentifier> Read(string text, IEnumerable<string> forms, IEnumerable<string> wholeMentionsAmong) =>
        new MentionReader(TextFolding.ForReading(text), new(null), wholeOnly: true).Read(Distinct(forms), Distinct(wholeMentionsAmong));

    private static List<string> Distinct(IEnumerable<string> forms) =>
        [.. forms.Where(f => f.Length >= 2).Select(TextFolding.ForReading).Distinct(StringComparer.OrdinalIgnoreCase)];

    private sealed class MentionReader(string text, CollectedIdentifiers found, bool wholeOnly)
    {
        internal List<NewsIdentifier> Read(List<string> forms, IEnumerable<string> among)
        {
            var mentions = SearchedNameForms.Mentions(text, among).ToHashSet();
            foreach (var form in forms.Take(MaxForms)) ReadForm(form, mentions);
            return found.Items;
        }

        private void ReadForm(string form, HashSet<(int Start, int End)> mentionsOfAll)
        {
            var asWord = wholeOnly && !form.Any(CjkText.IsCjk);
            var mentions = SearchedNameForms.Occurrences(text, form).Select(at => (Start: at, End: at + form.Length)).Where(mentionsOfAll.Contains).Take(MaxPerForm + 1).ToList();
            if (mentions.Count > 0 && AnonymisedGender().Match(form) is { Success: true } g) found.Add(NewsIdentifierKind.Gender, g.Groups["g"].Value);
            var read = 0;
            for (; read < Math.Min(MaxPerForm, mentions.Count) && !found.Full; read++) ReadMention(mentions[read].Start, mentions[read].End, asWord);
            if (read < mentions.Count) found.Bound();
        }

        private void ReadMention(int at, int end, bool asWord)
        {
            if (asWord && (InWord(text, at - 1) || InWord(text, end))) return;
            if (wholeOnly && !WholeMentions.IsWholeMention(text, at, end)) return;
            var (from, after) = (at > 0 && Opens.Contains(text[at - 1], StringComparison.Ordinal) ? at - 1 : at, end < text.Length && Closes.Contains(text[end], StringComparison.Ordinal) ? end + 1 : end);
            IdentifiersAfterName.After(text, after, found);
            JudgmentPartyLines.PartyLines(text, after, found);
            IdentifiersBeforeName.Before(text[Math.Max(0, from - MaxBefore)..from], found);
            EngagedOccupation.Engaged(text, after, found);
        }
    }

    private const string Opens = "「『“‘'\"＇＂", Closes = "」』”’'\"＇＂";

    private static bool InWord(string text, int i) =>
        i >= 0 && i < text.Length && char.IsLetterOrDigit(text[i]);

    [GeneratedRegex(@"^(?:[\p{IsCJKUnifiedIdeographs}A-Za-zＡ-Ｚ](?<g>[男女])|\p{IsCJKUnifiedIdeographs}{1,2}姓(?<g>[男女])\p{IsCJKUnifiedIdeographs}?)$")]
    private static partial Regex AnonymisedGender();
}

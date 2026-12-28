using System.Text.RegularExpressions;
using Aml.Core.PublicTextReading.NamedPersons;
using Aml.Core.PublicTextReading.Sentences;
using Aml.Core.SharedKernel.Normalization.NameForms;
using Aml.Core.SharedKernel.TextCleaning;

namespace Aml.Core.PublicTextReading.Identifiers;

public static partial class NewsIdentifiers
{
    private const int MaxForms = 20, MaxPerForm = 200, MaxBefore = 24;

    public static IReadOnlyList<NewsIdentifier> Read(WrittenText text, IEnumerable<string> forms, Action? bounded = null)
    {
        var searched = SearchedText.Of(text, forms);
        var distinct = Distinct(searched.Names);
        if (distinct.Count > MaxForms) bounded?.Invoke();
        return new MentionReader(searched.Text, new(bounded), wholeOnly: false).Read(distinct, distinct.Take(MaxForms));
    }

    public static IReadOnlyList<NewsIdentifier> Read(WrittenText text, IEnumerable<string> forms, IEnumerable<string> wholeMentionsAmong)
    {
        var among = wholeMentionsAmong.ToList();
        var searched = SearchedText.Of(text, among.Concat(forms));
        return new MentionReader(searched.Text, new(null), wholeOnly: true)
            .Read(Distinct(searched.Names.Skip(among.Count)), Distinct(searched.Names.Take(among.Count)));
    }

    private static List<string> Distinct(IEnumerable<string> forms) =>
        [.. forms.Where(f => f.Length >= 2).Distinct(StringComparer.OrdinalIgnoreCase)];

    private sealed class MentionReader(WrittenText written, CollectedIdentifiers found, bool wholeOnly)
    {
        private readonly string text = written.Read;

        internal List<NewsIdentifier> Read(List<string> forms, IEnumerable<string> among)
        {
            var bylines = NewsNames.Bylines(text);
            var mentions = SearchedNameForms.Mentions(text, among).Where(m => !bylines.Exists(b => b.At <= m.Start && m.End <= b.At + b.Length)).ToHashSet();
            foreach (var form in forms.Take(MaxForms)) ReadForm(form, mentions);
            return found.Items;
        }

        private void ReadForm(string form, HashSet<(int Start, int End)> mentionsOfAll)
        {
            var asWord = wholeOnly && !form.Any(TextCharacters.IsCjk);
            var mentions = SearchedNameForms.Occurrences(text, form).Select(at => (Start: at, End: at + form.Length)).Where(mentionsOfAll.Contains).Take(MaxPerForm + 1).ToList();
            if (mentions.Count > 0 && AnonymisedGender().Match(form) is { Success: true } g) found.Add(NewsIdentifierKind.Gender, g.Groups["g"].Value);
            var read = 0;
            for (; read < Math.Min(MaxPerForm, mentions.Count) && !found.Full; read++) ReadMention(mentions[read].Start, mentions[read].End, asWord);
            if (read < mentions.Count) found.Bound();
        }

        private void ReadMention(int at, int end, bool asWord)
        {
            if (asWord && (InWord(text, at - 1) || InWord(text, end))) return;
            var (from, after) = (at > 0 && Opens.Contains(text[at - 1], StringComparison.Ordinal) ? at - 1 : at, end < text.Length && Closes.Contains(text[end], StringComparison.Ordinal) ? end + 1 : end);
            found.TakesBirthDates = BirthDateAfterName.IsTheNamesOwn(text, from, after);
            var birth = BirthDateAfterName.Told(text, after);
            var tellsBirth = birth.Success && HasTwoCharacterGivenName(at, end) && WholeMentions.IsWholeOnLeft(text, at);
            if (tellsBirth) found.Add(NewsIdentifierKind.BirthDate, written.Part(birth));
            if (wholeOnly && !tellsBirth && !WholeMentions.IsWholeMention(text, at, end)) return;
            var before = Math.Max(0, from - MaxBefore);
            IdentifiersAfterName.After(written, after, found);
            JudgmentPartyLines.PartyLines(written, after, found);
            IdentifiersBeforeName.Before(written.Part(before, from - before), found);
            EngagedOccupation.Engaged(written, after, found);
        }

        private bool HasTwoCharacterGivenName(int at, int end) => end - at >= NativeNameForms.Surname(text[at..end]).Length + 2;
    }

    private const string Opens = "「『“‘'\"＇＂", Closes = "」』”’'\"＇＂";

    private static bool InWord(string text, int i) =>
        i >= 0 && i < text.Length && char.IsLetterOrDigit(text[i]);

    [GeneratedRegex(@"^(?:[\p{IsCJKUnifiedIdeographs}A-Za-zＡ-Ｚ](?<g>[男女])|\p{IsCJKUnifiedIdeographs}{1,2}姓(?<g>[男女])\p{IsCJKUnifiedIdeographs}?)$")]
    private static partial Regex AnonymisedGender();
}

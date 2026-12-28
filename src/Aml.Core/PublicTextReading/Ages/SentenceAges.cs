using System.Text.RegularExpressions;
using Aml.Core.PublicTextReading.NamedPersons;
using Aml.Core.PublicTextReading.Sentences;
using Aml.Core.SharedKernel.TextCleaning;
using static Aml.Core.PublicTextReading.Ages.StatedAgeWording;

namespace Aml.Core.PublicTextReading.Ages;

internal static class SentenceAges
{
    private const int LastWordReach = 16;

    internal sealed record Matcher(string Name, bool FullForm, Lazy<Regex> After, Lazy<Regex> Before);

    internal sealed record AgeSearch(IReadOnlyList<string> Names, Matcher[] Matchers)
    {
        internal static AgeSearch Of(IEnumerable<string> names)
        {
            var list = names.Where(n => n.Length > 0).Select(TextFolding.ForReading).Distinct(StringComparer.OrdinalIgnoreCase).Take(SentenceText.MaxNames).ToList();
            return new(list, [.. list.Select(MatcherOf)]);
        }

        private static Matcher MatcherOf(string n) => new(n, SearchedNameForms.IsFullForm(n),
            new(() => StatedAgeForms.AgeAfterName(n), isThreadSafe: false), new(() => StatedAgeForms.AgeBeforeName(n), isThreadSafe: false));
    }

    internal sealed class NameAges(bool fullForm)
    {
        internal bool FullForm => fullForm;
        internal List<StatedAge> Ages { get; } = [];
        internal List<Match> Read { get; } = [];
        internal int InvalidAges { get; private set; }

        internal void Add(string sentence, Match match, bool uncertain)
        {
            if (StatedAgeValue.TouchesOtherDigit(sentence, match.Groups["n"])) return;
            if (StatedAgeValue.Of(match, uncertain) is not { } age)
            {
                InvalidAges++;
                return;
            }
            Ages.Add(age);
            Read.Add(match);
        }
    }

    internal sealed record SentenceReading(List<NameAges> Named, List<StatedAge>? Unread);

    internal static SentenceReading? Read(string sentence, AgeSearch search)
    {
        var markers = StatedAgeForms.AgeMarkers().Matches(sentence);
        if (markers.Count == 0) return null;
        var chains = NumberChains.Of(sentence, search.Names);
        var named = search.Matchers.Where(m => SearchedNameForms.CanAppearIn(sentence, m.Name)).Select(m => ReadName(m, chains)).ToList();
        var read = new bool[sentence.Length];
        foreach (var match in named.SelectMany(n => n.Read)) Array.Fill(read, true, match.Index, match.Length);
        return new(named, UnreadAges.Read(chains, [.. markers.Where(m => !read[m.Index])]));
    }

    private static NameAges ReadName(Matcher m, NumberChains chains)
    {
        var sentence = chains.Sentence;
        var after = m.After.Value.Matches(sentence).Where(x => chains.IsMention(x.Groups["name"]) && !chains.IsLinked(x.Groups["n"])).ToList();
        var before = m.Before.Value.Matches(sentence)
            .Where(x => chains.IsMention(x.Groups["name"]) && (x.Groups["event"].Success || StartsClause(sentence, x.Groups["n"])) && !chains.IsLinked(x.Groups["n"])).ToList();
        var ages = new NameAges(m.FullForm);
        foreach (var match in after) ages.Add(sentence, match, !WholeMentions.IsWholeOnLeft(sentence, match.Index));
        foreach (var match in before) ages.Add(sentence, match, !WholeMentions.IsWholeOnRight(sentence, match.Index + match.Length) || Possessed(sentence, match));
        return ages;
    }

    private static bool Possessed(string sentence, Match match) =>
        sentence.AsSpan(match.Index + match.Length).TrimStart() is var rest && rest.StartsWith(Possessive, StringComparison.Ordinal)
        && rest[Possessive.Length..].TrimStart() is { IsEmpty: false } owned && !ClosesAfterPossessive.Contains(owned[0], StringComparison.Ordinal);

    private static bool StartsClause(string sentence, Group n)
    {
        var at = n.Index;
        while (at > 0 && char.IsWhiteSpace(sentence[at - 1])) at--;
        if (at == 0 || ClauseStarts.Contains(sentence[at - 1], StringComparison.Ordinal)) return true;
        var previous = sentence[at - 1];
        if (!char.IsLetter(previous) || CjkNumerals.Contains(previous, StringComparison.Ordinal) || NotBeforeAge.Contains(previous, StringComparison.Ordinal)) return false;
        var english = Dashes.Contains(sentence[n.Index + n.Length], StringComparison.Ordinal);
        return english ? at < n.Index && !RangeOrApproximation.Contains(LastWord(sentence, at)) : WholeMentions.IsWholeOnLeft(sentence, at);
    }

    private static string LastWord(string sentence, int end)
    {
        var start = end;
        while (start > 0 && end - start < LastWordReach && char.IsLetter(sentence[start - 1])) start--;
        return sentence[start..end];
    }
}

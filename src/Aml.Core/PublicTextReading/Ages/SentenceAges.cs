using System.Text.RegularExpressions;
using Aml.Core.PublicTextReading.NamedPersons;
using Aml.Core.SharedKernel.TextCleaning;
using static Aml.Core.PublicTextReading.Ages.StatedAgeWording;

namespace Aml.Core.PublicTextReading.Ages;

internal static class SentenceAges
{
    internal const int MaxNames = 100;

    private const int LastWordReach = 16;

    internal sealed record Matcher(string Name, Lazy<Regex> After, Lazy<Regex> Before);

    internal sealed record AgeSearch(IReadOnlyList<string> Names, Matcher[] Matchers)
    {
        internal static AgeSearch Of(IEnumerable<string> names, bool fullFormsOnly)
        {
            var list = names.Where(n => n.Length > 0 && (!fullFormsOnly || SearchedNameForms.IsFullForm(n))).Select(TextFolding.ForReading).Distinct(StringComparer.OrdinalIgnoreCase).Take(MaxNames).ToList();
            return new(list, [.. list.Select(MatcherOf)]);
        }

        private static Matcher MatcherOf(string n) =>
            new(n, new(() => StatedAgeForms.AgeAfterName(n), isThreadSafe: false), new(() => StatedAgeForms.AgeBeforeName(n), isThreadSafe: false));
    }

    internal sealed class NameAges
    {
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

    internal sealed class KeptAges
    {
        private readonly Dictionary<string, NameAges> _byName = [];

        internal void Keep(Matcher m, NameAges ages) => _byName[m.Name] = ages;

        internal NameAges? Reused(Matcher m) => _byName.GetValueOrDefault(m.Name);
    }

    internal sealed record SentenceReading(List<StatedAge> Closed, List<StatedAge> Unread, int InvalidAges, bool HoldsUnreadAge, KeptAges Kept, NumberChains Chains);

    internal static IEnumerable<StatedAge> ReadClosed(string sentence, AgeSearch search) =>
        StatedAgeForms.AgeMarkers().IsMatch(sentence) ? Closed(sentence, search, new KeptAges(), NumberChains.Of(sentence, search.Names)) : [];

    internal static SentenceReading? ReadAll(string sentence, AgeSearch search)
    {
        var markers = StatedAgeForms.AgeMarkers().Matches(sentence);
        if (markers.Count == 0) return null;
        var (invalid, read, kept) = (0, new bool[sentence.Length], new KeptAges());
        var chains = NumberChains.Of(sentence, search.Names);
        var named = new List<NameAges>();
        foreach (var m in search.Matchers.Where(m => SearchedNameForms.CanAppearIn(sentence, m.Name)))
        {
            var ages = ReadName(sentence, m, chains);
            named.Add(ages);
            invalid += ages.InvalidAges;
            Mark(read, ages.Read);
            kept.Keep(m, ages);
        }
        var unread = UnreadAges.Read(sentence, chains, markers, read);
        return new([.. named.SelectMany(n => n.Ages)], unread ?? [], invalid, unread is not null, kept, chains);
    }

    internal static IEnumerable<StatedAge> ReadAgain(string sentence, AgeSearch search, SentenceReading first) => Closed(sentence, search, first.Kept, first.Chains);

    private static IEnumerable<StatedAge> Closed(string sentence, AgeSearch search, KeptAges kept, NumberChains chains) =>
        search.Matchers.Where(m => SearchedNameForms.CanAppearIn(sentence, m.Name)).SelectMany(m => (kept.Reused(m) ?? ReadName(sentence, m, chains)).Ages);

    private static void Mark(bool[] read, List<Match> matches)
    {
        foreach (var match in matches) Array.Fill(read, true, match.Index, match.Length);
    }

    private static NameAges ReadName(string sentence, Matcher m, NumberChains chains)
    {
        var after = m.After.Value.Matches(sentence).Where(x => chains.IsMention(x.Groups["name"]) && !chains.IsLinked(x.Groups["n"])).ToList();
        var before = m.Before.Value.Matches(sentence)
            .Where(x => chains.IsMention(x.Groups["name"]) && (x.Groups["event"].Success || StartsClause(sentence, x.Groups["n"])) && !chains.IsLinked(x.Groups["n"])).ToList();
        var ages = new NameAges();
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

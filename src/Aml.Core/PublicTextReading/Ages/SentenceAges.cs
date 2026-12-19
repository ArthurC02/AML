using System.Text.RegularExpressions;
using Aml.Core.PublicTextReading.NamedPersons;
using Aml.Core.SharedKernel;
using static Aml.Core.PublicTextReading.Ages.StatedAgeWording;

namespace Aml.Core.PublicTextReading.Ages;

/// <summary>The ages one sentence states of each searched name: identity-adjudication.md#age-stated-in-a-source.</summary>
internal static class SentenceAges
{
    internal const int MaxNames = 100;

    // Longer than any RangeOrApproximation word, so the tail of a longer word is never one of them.
    private const int LastWordReach = 16;

    internal sealed record Matcher(string Name, bool AsWord, Lazy<Regex> After, Lazy<Regex> Before);

    internal sealed record AgeSearch(IReadOnlyList<string> Names, Matcher[] Matchers)
    {
        internal static AgeSearch Of(IEnumerable<string> names, bool fullFormsOnly)
        {
            // ponytail: the first 100 names only, since each name is searched in every sentence (cost names × text length,
            // identity-adjudication.md#evidence-groups). Such a Profile's ages never conclude (SearchesEveryName).
            var list = names.Where(n => n.Length > 0 && (!fullFormsOnly || SearchedNameForms.IsFullForm(n))).Take(MaxNames).Select(TextFolding.ForReading).ToList();
            return new(list, [.. list.Select(n => MatcherOf(n, asWord: fullFormsOnly && !SearchedNameForms.IsCjkName(n)))]);
        }

        private static Matcher MatcherOf(string n, bool asWord) =>
            new(n, asWord, new(() => StatedAgeForms.AgeAfterName(n, asWord), isThreadSafe: false), new(() => StatedAgeForms.AgeBeforeName(n, asWord), isThreadSafe: false));
    }

    internal sealed class NameAges(bool matched)
    {
        internal bool Matched => matched;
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
        private readonly Dictionary<(string Name, bool AsWord), NameAges> _byName = [];

        internal void Keep(Matcher m, NameAges ages) => _byName[(m.Name, m.AsWord)] = ages;

        // Where a name matched nothing without word bounds, its whole-word search matches nothing either.
        internal IEnumerable<StatedAge>? Reused(Matcher m) =>
            _byName.TryGetValue((m.Name, m.AsWord), out var known) ? known.Ages
            : m.AsWord && _byName.TryGetValue((m.Name, false), out var loose) && !loose.Matched ? [] : null;
    }

    /// <summary>Unread: the uncertain ages of the expressions no closed form read (<see cref="UnreadAges"/>).</summary>
    internal sealed record SentenceReading(List<StatedAge> Closed, List<StatedAge> Unread, int InvalidAges, bool HoldsUnreadAge, KeptAges Kept, NumberChains Chains);

    internal static IEnumerable<StatedAge> ReadClosed(string sentence, AgeSearch search) =>
        StatedAgeForms.AgeMarkers().IsMatch(sentence) ? Closed(sentence, search, new KeptAges(), NumberChains.Of(sentence, search.Names)) : [];

    /// <summary>Null when the sentence holds no age marker.</summary>
    internal static SentenceReading? ReadAll(string sentence, AgeSearch search)
    {
        var markers = StatedAgeForms.AgeMarkers().Matches(sentence);
        if (markers.Count == 0) return null;
        var (closed, invalid, read, kept) = (new List<StatedAge>(), 0, new bool[sentence.Length], new KeptAges());
        var chains = NumberChains.Of(sentence, search.Names);
        foreach (var m in search.Matchers.Where(m => SearchedNameForms.CanAppearIn(sentence, m.Name)))
        {
            var ages = ReadName(sentence, m, chains);
            closed.AddRange(ages.Ages);
            invalid += ages.InvalidAges;
            Mark(read, ages.Read);
            kept.Keep(m, ages);
        }
        var unread = UnreadAges.Read(sentence, chains, markers, read);
        return new(closed, unread ?? [], invalid, unread is not null, kept, chains);
    }

    /// <summary>The full forms' closed forms in a sentence <see cref="ReadAll"/> read, reusing what it kept.</summary>
    internal static IEnumerable<StatedAge> ReadAgain(string sentence, AgeSearch search, SentenceReading first) => Closed(sentence, search, first.Kept, first.Chains);

    private static IEnumerable<StatedAge> Closed(string sentence, AgeSearch search, KeptAges kept, NumberChains chains) =>
        search.Matchers.Where(m => SearchedNameForms.CanAppearIn(sentence, m.Name)).SelectMany(m => kept.Reused(m) ?? ReadName(sentence, m, chains).Ages);

    private static void Mark(bool[] read, List<Match> matches)
    {
        foreach (var match in matches) Array.Fill(read, true, match.Index, match.Length);
    }

    private static NameAges ReadName(string sentence, Matcher m, NumberChains chains)
    {
        // Two passes, so one mention between two ages (30歲的張文華（45歲）) gives both.
        var after = m.After.Value.Matches(sentence).Where(x => !chains.IsLinked(x.Groups["n"])).ToList();
        var before = m.Before.Value.Matches(sentence)
            .Where(x => (x.Groups["event"].Success || StartsClause(sentence, x.Groups["n"])) && !chains.IsLinked(x.Groups["n"])).ToList();
        var ages = new NameAges(after.Count + before.Count > 0);
        foreach (var match in after) ages.Add(sentence, match, !WholeMentions.IsWholeOnLeft(sentence, match.Index));
        foreach (var match in before) ages.Add(sentence, match, !WholeMentions.IsWholeOnRight(sentence, match.Index + match.Length));
        return ages;
    }

    // An age before the name starts a clause: the sentence's start, clause punctuation or an opening bracket, or a word that
    // joins no numbers (a role word or safe preceder for Chinese, WholeMentions; for English any but RangeOrApproximation's);
    // any other symbol, a numeral or a decimal point leaves the form unread (＞30歲的, 2.5歲的, ~30-year-old).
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

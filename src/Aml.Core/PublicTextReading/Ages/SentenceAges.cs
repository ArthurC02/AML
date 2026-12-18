using System.Text.RegularExpressions;
using Aml.Core.PublicTextReading.NamedPersons;
using Aml.Core.SharedKernel;

namespace Aml.Core.PublicTextReading.Ages;

/// <summary>The ages one sentence states of each searched name: identity-adjudication.md#age-stated-in-a-source.</summary>
internal static class SentenceAges
{
    internal const int MaxNames = 100;

    internal sealed record Matcher(string Name, bool AsWord, Lazy<Regex> After, Lazy<Regex> Before);

    internal static (List<string> List, Matcher[] Matchers) Search(IEnumerable<string> names, bool fullFormsOnly)
    {
        // ponytail: the first 100 names only, since each name is searched in every sentence (cost names × text length,
        // identity-adjudication.md#evidence-groups). Such a Profile's ages never conclude (SearchesEveryName).
        var list = names.Where(n => n.Length > 0 && (!fullFormsOnly || SearchedNameForms.IsFullForm(n))).Take(MaxNames).Select(TextFolding.ForReading).ToList();
        var matchers = list.Select(n =>
        {
            var asWord = fullFormsOnly && !SearchedNameForms.IsCjkName(n);
            return new Matcher(n, asWord, new(() => StatedAgeForms.AgeAfterName(n, asWord), isThreadSafe: false), new(() => StatedAgeForms.AgeBeforeName(n, asWord), isThreadSafe: false));
        }).ToArray();
        return (list, matchers);
    }

    internal sealed record NameAges(List<(int Age, bool StatedAtEventTime, bool Uncertain)> Ages, bool Matched);

    // Where a name matched nothing without word bounds, its whole-word search matches nothing either. intervals: given, any
    // age expression no closed form read in a sentence naming a searched form calls unreadAge (UnreadAges).
    internal static void Read(string sentence, (List<string> List, Matcher[] Matchers) search, List<(int Age, bool StatedAtEventTime, bool Uncertain)> found,
        Action? invalidAge, Dictionary<(string, bool), NameAges>? store, Dictionary<(string, bool), NameAges>? reuse, List<(int Low, int High)>? intervals = null, Action? unreadAge = null)
    {
        if (!StatedAgeForms.AgeMarkers().IsMatch(sentence)) return;
        var read = intervals is null ? null : new bool[sentence.Length];
        foreach (var m in search.Matchers) ReadName(sentence, m, found, invalidAge, store, reuse, read);
        if (read is null || !search.List.Any(n => Named(sentence, n))) return;
        if (UnreadAges.Read(sentence, search.List, read, intervals!)) unreadAge?.Invoke();
    }

    private static bool Named(string sentence, string name) =>
        sentence.Contains(name, name.All(SearchedNameForms.HasNoCaseEquivalent) ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase);

    private static void ReadName(string sentence, Matcher m, List<(int Age, bool StatedAtEventTime, bool Uncertain)> found, Action? invalidAge,
        Dictionary<(string, bool), NameAges>? store, Dictionary<(string, bool), NameAges>? reuse, bool[]? read)
    {
        if (!SearchedNameForms.CanAppearIn(sentence, m.Name)) return;
        if (reuse?.TryGetValue((m.Name, m.AsWord), out var known) == true)
        {
            found.AddRange(known.Ages);
            return;
        }
        if (m.AsWord && reuse?.TryGetValue((m.Name, false), out var loose) == true && !loose.Matched) return;
        var mine = new List<(int, bool, bool)>();
        // Two passes, so one mention between two ages (30歲的張文華（45歲）) gives both.
        var after = m.After.Value.Matches(sentence);
        foreach (Match match in after) AddAge(sentence, match, !WholeMentions.IsWholeOnLeft(sentence, match.Index), mine, invalidAge, read);
        var before = m.Before.Value.Matches(sentence).Where(x => x.Groups["event"].Success || StartsClause(sentence, x.Groups["n"])).ToList();
        foreach (var match in before) AddAge(sentence, match, !WholeMentions.IsWholeOnRight(sentence, match.Index + match.Length), mine, invalidAge, read);
        found.AddRange(mine);
        if (store is not null) store[(m.Name, m.AsWord)] = new(mine, after.Count + before.Count > 0);
    }

    // An age before the name starts a clause: the sentence's start, clause punctuation or an opening bracket, or a word that
    // joins no numbers (a role word or safe preceder for Chinese, WholeMentions; for English any but RangeOrApproximation's);
    // any other symbol, a numeral or a decimal point leaves the form unread (＞30歲的, 2.5歲的, ~30-year-old).
    private static bool StartsClause(string sentence, Group n)
    {
        var at = n.Index;
        while (at > 0 && char.IsWhiteSpace(sentence[at - 1])) at--;
        if (at == 0 || StatedAgeForms.ClauseStarts.Contains(sentence[at - 1], StringComparison.Ordinal)) return true;
        var previous = sentence[at - 1];
        if (!char.IsLetter(previous) || StatedAgeForms.CjkNumerals.Contains(previous, StringComparison.Ordinal) || StatedAgeForms.NotBeforeAge.Contains(previous, StringComparison.Ordinal)) return false;
        return sentence[n.Index + n.Length] == '-' ? at < n.Index && !RangeOrApproximation.Contains(LastWord(sentence, at)) : WholeMentions.IsWholeOnLeft(sentence, at);
    }

    private static readonly HashSet<string> RangeOrApproximation = new(
        ["to", "or", "and", "about", "nearly", "almost", "over", "under", "around", "approximately", "roughly", "least", "than", "circa", "some", "approx"],
        StringComparer.OrdinalIgnoreCase);

    private static string LastWord(string sentence, int end)
    {
        var start = end;
        while (start > 0 && end - start < 16 && char.IsLetter(sentence[start - 1])) start--;
        return sentence[start..end];
    }

    private static void AddAge(string sentence, Match match, bool uncertain, List<(int, bool, bool)> mine, Action? invalidAge, bool[]? read)
    {
        if (StatedAgeValue.TouchesOtherDigit(sentence, match.Groups["n"])) return;
        if (StatedAgeValue.Of(match) is not var (age, atEvent))
        {
            invalidAge?.Invoke();
            return;
        }
        mine.Add((age, atEvent, uncertain));
        if (read is not null) Array.Fill(read, true, match.Index, match.Length);
    }
}

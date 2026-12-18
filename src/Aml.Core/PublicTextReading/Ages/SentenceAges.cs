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

    // Where a name matched nothing without word bounds, its whole-word search matches nothing either.
    internal static void Read(string sentence, (List<string> List, Matcher[] Matchers) search, List<(int Age, bool StatedAtEventTime, bool Uncertain)> found,
        Action? invalidAge, Dictionary<(string, bool), NameAges>? store, Dictionary<(string, bool), NameAges>? reuse)
    {
        found.AddRange(RespectivelyAges.AgesFromRespectivelyLists(sentence, search.List, invalidAge).Select(a => (a.Age, false, a.Uncertain)));
        if (!StatedAgeForms.AgeMarker().IsMatch(sentence)) return;
        foreach (var m in search.Matchers) ReadName(sentence, m, found, invalidAge, store, reuse);
    }

    private static void ReadName(string sentence, Matcher m, List<(int Age, bool StatedAtEventTime, bool Uncertain)> found, Action? invalidAge,
        Dictionary<(string, bool), NameAges>? store, Dictionary<(string, bool), NameAges>? reuse)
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
        foreach (Match match in after) AddAge(sentence, match, !WholeMentions.IsWholeOnLeft(sentence, match.Index), mine, invalidAge);
        var before = m.Before.Value.Matches(sentence);
        foreach (Match match in before) AddAge(sentence, match, !WholeMentions.IsWholeOnRight(sentence, match.Index + match.Length), mine, invalidAge);
        found.AddRange(mine);
        if (store is not null) store[(m.Name, m.AsWord)] = new(mine, after.Count + before.Count > 0);
    }

    private static void AddAge(string sentence, Match match, bool uncertain, List<(int, bool, bool)> mine, Action? invalidAge)
    {
        if (StatedAgeValue.TouchesOtherDigit(sentence, match.Groups["n"])) return;
        if (StatedAgeValue.Of(match) is var (age, atEvent)) mine.Add((age, atEvent, uncertain));
        else invalidAge?.Invoke();
    }
}

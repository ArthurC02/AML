using System.Text.RegularExpressions;
using Aml.Core.PublicTextReading.NamedPersons;
using Aml.Core.PublicTextReading.Sentences;
using Aml.Core.SharedKernel.TextCleaning;
using static Aml.Core.PublicTextReading.Ages.StatedAgeWording;

namespace Aml.Core.PublicTextReading.Ages;

internal sealed class SearchedName(string name)
{
    private const int LastWordReach = 16;

    private readonly Lazy<Regex> _ageAfter = new(() => StatedAgeForms.AgeAfterName(name), isThreadSafe: false), _ageBefore = new(() => StatedAgeForms.AgeBeforeName(name), isThreadSafe: false);

    internal string Name => name;
    internal bool FullForm { get; } = SearchedNameForms.IsFullForm(name);

    internal static SearchedName[] Of(IEnumerable<string> names) =>
        [.. names.Where(n => n.Length > 0).Select(TextFolding.ForReading).Distinct(StringComparer.OrdinalIgnoreCase).Take(SentenceText.MaxNames).Select(n => new SearchedName(n))];

    internal NameAges AgesIn(NumberChains chains)
    {
        var sentence = chains.Sentence;
        var after = _ageAfter.Value.Matches(sentence).Where(x => chains.IsMention(x.Groups["name"]) && !chains.IsLinked(x.Groups["n"])).ToList();
        var before = _ageBefore.Value.Matches(sentence)
            .Where(x => chains.IsMention(x.Groups["name"]) && (x.Groups["event"].Success || StartsClause(sentence, x.Groups["n"])) && !chains.IsLinked(x.Groups["n"])).ToList();
        var ages = new NameAges(FullForm);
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

internal sealed class NameAges(bool fullForm)
{
    internal bool FullForm => fullForm;
    internal List<StatedAge> Ages { get; } = [];
    internal List<Match> Read { get; } = [];
    internal int InvalidAges { get; private set; }

    internal void Add(string sentence, Match match, bool uncertain)
    {
        if (StatedAgeForms.TouchesOtherDigit(sentence, match.Groups["n"])) return;
        if (StatedAgeForms.Stated(match, uncertain) is not { } age)
        {
            InvalidAges++;
            return;
        }
        Ages.Add(age);
        Read.Add(match);
    }
}

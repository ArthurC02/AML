using Aml.Core.SharedKernel.Normalization;
using Aml.Core.SharedKernel.TextCleaning;

namespace Aml.Core.PublicTextReading.Ages;

internal static class StatedAges
{
    internal static int? FindStatedAge(string text, IEnumerable<string> names) =>
        FindAll(text, names).Where(a => !a.Uncertain).Select(a => a.Age).Distinct().ToList() is [var one] ? one : null;

    internal static List<StatedAge> FindAll(string text, IEnumerable<string> names)
    {
        var search = SentenceAges.AgeSearch.Of(names, fullFormsOnly: false);
        return [.. CjkText.Sentences(TextFolding.ForReading(text)).SelectMany(sentence => SentenceAges.ReadClosed(sentence, search))];
    }

    internal sealed record TextAges(List<StatedAge> Ages, List<StatedAge> FullFormAges, int InvalidAges, bool HoldsUnreadAge);

    internal static TextAges FindBoth(string text, IReadOnlyList<string> names)
    {
        var (any, full) = (SentenceAges.AgeSearch.Of(names, fullFormsOnly: false), SentenceAges.AgeSearch.Of(names, fullFormsOnly: true));
        var (closed, unread, fullForms) = (new List<StatedAge>(), new List<StatedAge>(), new List<StatedAge>());
        var (invalid, holdsUnread) = (0, false);
        var readings = CjkText.Sentences(TextFolding.ForReading(text)).Select(sentence => (Sentence: sentence, First: SentenceAges.ReadAll(sentence, any)));
        foreach (var (sentence, first) in readings.Where(r => r.First is not null).Select(r => (r.Sentence, r.First!)))
        {
            closed.AddRange(first.Closed);
            unread.AddRange(first.Unread);
            (invalid, holdsUnread) = (invalid + first.InvalidAges, holdsUnread || first.HoldsUnreadAge);
            fullForms.AddRange(SentenceAges.ReadAgain(sentence, full, first));
        }
        return new([.. closed, .. unread], fullForms, invalid, holdsUnread);
    }

    internal static bool SearchesEveryName(IEnumerable<string> names) => names.Count(n => n.Length > 0) <= SentenceAges.MaxNames;
}

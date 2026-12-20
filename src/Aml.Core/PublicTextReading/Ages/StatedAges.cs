using Aml.Core.SharedKernel.Normalization;
using Aml.Core.SharedKernel.TextCleaning;

namespace Aml.Core.PublicTextReading.Ages;

/// <summary>extraction-and-normalization.md#ages-in-source-text.</summary>
internal static class StatedAges
{
    /// <summary>Exactly one distinct certain age for the names; several, or only uncertain ones, give none.</summary>
    internal static int? FindStatedAge(string text, IEnumerable<string> names) =>
        FindAll(text, names).Where(a => !a.Uncertain).Select(a => a.Age).Distinct().ToList() is [var one] ? one : null;

    /// <summary>Uncertain: the name not whole on the side away from its age (25歲的張文華明, 張文華45歲 for 文華); it blocks as any
    /// age, but never concludes.</summary>
    internal static List<StatedAge> FindAll(string text, IEnumerable<string> names)
    {
        var search = SentenceAges.AgeSearch.Of(names, fullFormsOnly: false);
        return [.. CjkText.Sentences(TextFolding.ForReading(text)).SelectMany(sentence => SentenceAges.ReadClosed(sentence, search))];
    }

    /// <summary>Ages: any name form's closed forms, then its unread expressions' (<see cref="UnreadAges"/>); FullFormAges: closed forms only.</summary>
    internal sealed record TextAges(List<StatedAge> Ages, List<StatedAge> FullFormAges, int InvalidAges, bool HoldsUnreadAge);

    /// <summary>Any name form and full forms only in one pass: a name searched the same way in both is matched once per sentence.</summary>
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

    /// <summary>Only then may the ages conclude: which forms a longer Profile's search covers depends on their order.</summary>
    internal static bool SearchesEveryName(IEnumerable<string> names) => names.Count(n => n.Length > 0) <= SentenceAges.MaxNames;
}

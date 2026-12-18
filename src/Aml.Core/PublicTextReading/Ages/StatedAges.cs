using Aml.Core.SharedKernel;
using Aml.Core.SharedKernel.Normalization;

namespace Aml.Core.PublicTextReading.Ages;

/// <summary>extraction-and-normalization.md#ages-in-source-text.</summary>
internal static class StatedAges
{
    /// <summary>Exactly one distinct certain age for the names; several, or only uncertain ones, give none.</summary>
    internal static int? FindStatedAge(string text, IEnumerable<string> names) =>
        FindAll(text, names).Where(a => !a.Uncertain).Select(a => a.Age).Distinct().ToList() is [var one] ? one : null;

    /// <summary>Uncertain: the name not whole on the side away from its age (25歲的張文華明, 張文華45歲 for 文華); it blocks as any
    /// age, but never concludes.</summary>
    internal static List<(int Age, bool StatedAtEventTime, bool Uncertain)> FindAll(string text, IEnumerable<string> names, bool fullFormsOnly = false, Action? invalidAge = null)
    {
        var search = SentenceAges.Search(names, fullFormsOnly);
        var found = new List<(int Age, bool StatedAtEventTime, bool Uncertain)>();
        foreach (var sentence in CjkText.Sentences(TextFolding.ForReading(text)))
            SentenceAges.Read(sentence, search, found, invalidAge, store: null, reuse: null);
        return found;
    }

    /// <summary>
    /// Any name form and full forms only in one pass: a name searched the same way in both is matched once per sentence.
    /// Intervals: the uncertain ages of expressions no closed form read (<see cref="UnreadAges"/>).
    /// </summary>
    internal static (List<(int Age, bool StatedAtEventTime, bool Uncertain)> All, List<(int Age, bool StatedAtEventTime, bool Uncertain)> FullForms, List<(int Low, int High)> Intervals) FindBoth(
        string text, IReadOnlyList<string> names, Action? invalidAge = null, Action? unreadAge = null)
    {
        var (any, full) = (SentenceAges.Search(names, fullFormsOnly: false), SentenceAges.Search(names, fullFormsOnly: true));
        var (all, fullForms, intervals) = (new List<(int, bool, bool)>(), new List<(int, bool, bool)>(), new List<(int, int)>());
        var shared = new Dictionary<(string, bool), SentenceAges.NameAges>();
        foreach (var sentence in CjkText.Sentences(TextFolding.ForReading(text)))
        {
            shared.Clear();
            SentenceAges.Read(sentence, any, all, invalidAge, store: shared, reuse: null, intervals, unreadAge);
            SentenceAges.Read(sentence, full, fullForms, invalidAge: null, store: null, reuse: shared);
        }
        return (all, fullForms, intervals);
    }

    /// <summary>Only then may the ages conclude: which forms a longer Profile's search covers depends on their order.</summary>
    internal static bool SearchesEveryName(IEnumerable<string> names) => names.Count(n => n.Length > 0) <= SentenceAges.MaxNames;
}

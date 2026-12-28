using Aml.Core.PublicTextReading.Sentences;
using Aml.Core.SharedKernel.Normalization;

namespace Aml.Core.PublicTextReading.Ages;

internal static class StatedAges
{
    internal sealed record TextAges(List<StatedAge> Ages, List<StatedAge> FullFormAges, int InvalidAges, bool HoldsUnreadAge);

    internal static int? FindStatedAge(WrittenText text, IEnumerable<string> names) =>
        Read(text, names).Ages.Where(a => !a.Uncertain).Select(a => a.Age).Distinct().ToList() is [var one] ? one : null;

    internal static TextAges Read(WrittenText text, IEnumerable<string> names)
    {
        var searched = SearchedText.Of(text, names);
        var searchedNames = SearchedName.Of(searched.Names);
        var sentences = CjkText.Sentences(searched.Text.Read).Select(s => SentenceAges.Read(s, searchedNames)).OfType<SentenceAges>().ToList();
        var named = sentences.SelectMany(s => s.Named).ToList();
        var unread = sentences.Select(s => s.Unread).OfType<List<StatedAge>>().ToList();
        return new([.. named.SelectMany(n => n.Ages), .. unread.SelectMany(ages => ages)], [.. named.Where(n => n.FullForm).SelectMany(n => n.Ages)],
            named.Sum(n => n.InvalidAges), unread.Count > 0);
    }

    internal static bool SearchesEveryName(IEnumerable<string> names) => names.Count(n => n.Length > 0) <= SentenceText.MaxNames;
}

using Aml.Core.PublicTextReading.NewsModels.Asking.Questions;

namespace Aml.Core.PublicTextReading.NewsModels.CrossSentence;

internal static class PersonCodes
{
    internal const int First = 31, Base = 60, MaxNames = Base * Base;

    internal static int[] Code(int n) => [First + n % Base, First + n / Base];

    internal static int[][]? Of(IEnumerable<string> tagged, IReadOnlyList<TaggedEntity> roster)
    {
        var slots = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var name in tagged.Concat(roster.Select(e => e.Name))) slots.TryAdd(name, slots.Count);
        if (slots.Count > MaxNames) return null;
        var codes = roster.Select(e => Code(slots[e.Name])).ToArray();
        return codes.Select(t => (t[0], t[1])).Distinct().Count() != roster.Count ? null : codes;
    }
}

using Aml.Core.PublicTextReading.NamedPersons;

namespace Aml.Core.PublicTextReading.Ages;

internal sealed record SentenceAges(List<NameAges> Named, List<StatedAge>? Unread)
{
    internal static SentenceAges? Read(string sentence, SearchedName[] names)
    {
        var markers = StatedAgeForms.AgeMarkers().Matches(sentence);
        if (markers.Count == 0) return null;
        var chains = NumberChains.Of(sentence, names.Select(n => n.Name));
        var named = names.Where(n => SearchedNameForms.CanAppearIn(sentence, n.Name)).Select(n => n.AgesIn(chains)).ToList();
        var read = new bool[sentence.Length];
        foreach (var match in named.SelectMany(n => n.Read)) Array.Fill(read, true, match.Index, match.Length);
        return new(named, UnreadAges.Read(chains, [.. markers.Where(m => !read[m.Index])]));
    }
}

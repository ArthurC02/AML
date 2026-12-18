using Aml.Core.PublicTextReading.Identifiers;
using Aml.Core.PublicTextReading.NamedPersons;
using Aml.Core.SharedKernel.Normalization;

namespace Aml.Core.PublicTextReading.Digest;

public static partial class NewsDigests
{
    // Every other occurrence of a name found so is a mention too.
    private static List<Mention> Mentions(string text, List<string> names, HashSet<string> surnames)
    {
        var found = new List<Mention>();
        var shown = names.FirstOrDefault(n => text.Contains(n, StringComparison.OrdinalIgnoreCase));
        foreach (var name in names.OrderByDescending(n => n.Length))
            NameOccurrences.AddAll(found, text, name, ProfileKey, shown ?? name, NewsMatch.ProfileName);
        foreach (var name in NewsNames.OtherNames(text).Distinct(StringComparer.Ordinal).Take(MaxPeople))
        {
            // Only the Profile's own name is theirs: 王明 is not 王明華.
            var profile = names.Contains(name, StringComparer.OrdinalIgnoreCase);
            NameOccurrences.AddAll(found, text, name, profile ? ProfileKey : name, profile ? shown ?? name : name, profile ? NewsMatch.ProfileName : NewsMatch.OtherPerson);
        }
        // The count is checked after the next match is read, as a loop that breaks at the bound reads it.
        foreach (var m in NativeNameForms.Anonymised().Matches(text).TakeWhile(_ => found.Count < MaxFound)) AnonymisedForms.AddAnonymous(found, text, m, surnames);
        return AnonymisedForms.LinkAliases(OnePerPlace(text, found));
    }

    // One mention per place, the longest; then the role written just before it.
    private static List<Mention> OnePerPlace(string text, List<Mention> found)
    {
        var kept = new List<Mention>();
        var end = 0;
        foreach (var m in found.OrderBy(m => m.At).ThenByDescending(m => m.Length).TakeWhile(_ => kept.Count < Mention.MaxMentions)) end = Keep(kept, text, m, end);
        return kept;
    }

    // The end of the place the mention takes, or of the place before it when the mention falls inside that one.
    private static int Keep(List<Mention> kept, string text, Mention m, int end)
    {
        if (m.At < end) return end;
        kept.Add(m with { Role = m.Role ?? NewsRoles.RoleBefore(text, m.At) });
        return m.At + m.Length;
    }

    private static List<(NewsPerson Person, IReadOnlyList<(int At, int Length)> Mentions)> People(string text, List<Mention> mentions) =>
        mentions.GroupBy(m => m.Key, StringComparer.Ordinal)
            .OrderBy(g => g.Key == ProfileKey ? 0 : g.First().Match == NewsMatch.ProfileSurname ? 1 : 2).ThenBy(g => g.First().At)
            .Take(MaxPeople)
            .Select(g =>
            {
                var roles = g.Select(m => m.Role).OfType<string>().Distinct(StringComparer.Ordinal).ToList();
                var identifiers = NewsIdentifiers.Read(text, g.Select(m => m.Name))
                    .Where(i => i.Kind != NewsIdentifierKind.Occupation || !roles.Contains(i.Text!, StringComparer.Ordinal)).ToList();
                var person = new NewsPerson((g.FirstOrDefault(m => !m.Anonymous) ?? g.First()).Name, g.First().Match, roles, NewsRoles.Party(roles), g.Count(), identifiers);
                return (person, (IReadOnlyList<(int, int)>)g.Select(m => (m.At, m.Length)).ToList());
            })
            .ToList();
}

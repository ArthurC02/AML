using Aml.Core.PublicTextReading.Identifiers;
using Aml.Core.PublicTextReading.NamedPersons;
using Aml.Core.SharedKernel.Normalization.NameForms;

namespace Aml.Core.PublicTextReading.Digest;

public static partial class NewsDigests
{
    private static List<Mention> Mentions(string text, List<string> names, HashSet<string> surnames)
    {
        var found = new List<Mention>();
        var shown = names.FirstOrDefault(n => text.Contains(n, StringComparison.OrdinalIgnoreCase));
        var own = SearchedNameForms.Mentions(text, names).Where(o => !NameOccurrences.GoesOnAsLongerName(text, o.End - o.Start, o.Start))
            .GroupBy(o => text[o.Start..o.End], StringComparer.OrdinalIgnoreCase).SelectMany(g => g.Take(Mention.MaxPerName));
        found.AddRange(own.Select(o => new Mention(o.Start, o.End - o.Start, ProfileKey, shown ?? text[o.Start..o.End], NewsMatch.ProfileName, null)));
        foreach (var name in NewsNames.OtherNames(text).Distinct(StringComparer.Ordinal).Take(MaxPeople))
        {
            var profile = names.Contains(name, StringComparer.OrdinalIgnoreCase);
            var (key, written, match) = profile ? (ProfileKey, shown ?? name, NewsMatch.ProfileName) : (name, name, NewsMatch.OtherPerson);
            found.AddRange(NameOccurrences.Of(text, name).Take(Mention.MaxPerName).Select(at => new Mention(at, name.Length, key, written, match, null)));
        }
        found.AddRange(NativeNameForms.Anonymised().Matches(text).Select(m => AnonymisedForms.Anonymous(text, m, surnames)).OfType<Mention>().Take(MaxFound - found.Count));
        return AnonymisedForms.LinkAliases(OnePerPlace(text, found));
    }

    private static List<Mention> OnePerPlace(string text, List<Mention> found)
    {
        var covered = new bool[text.Length];
        var kept = found.OrderByDescending(m => m.Length).ThenBy(m => m.At).Where(m => SearchedNameForms.Claims(covered, m.At, m.Length)).ToList();
        return [.. kept.OrderBy(m => m.At).Take(Mention.MaxMentions).Select(m => m with { Role = m.Role ?? NewsRoles.RoleBefore(text, m.At) })];
    }

    private static List<(NewsPerson Person, IReadOnlyList<(int At, int Length)> Mentions)> People(string text, List<Mention> mentions) =>
        mentions.GroupBy(m => m.Key, StringComparer.Ordinal)
            .OrderBy(g => ProfileFirst(g.First())).ThenBy(g => g.First().At)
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

    private static int ProfileFirst(Mention mention) => mention switch
    {
        { Key: ProfileKey } => 0,
        { Match: NewsMatch.ProfileSurname } => 1,
        _ => 2,
    };
}

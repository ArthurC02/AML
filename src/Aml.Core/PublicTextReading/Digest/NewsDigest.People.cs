using Aml.Core.PublicTextReading.Identifiers;
using Aml.Core.PublicTextReading.NamedPersons;
using Aml.Core.PublicTextReading.Sentences;
using Aml.Core.SharedKernel.Normalization.NameForms;
using Aml.Core.SharedKernel.TextCleaning;

namespace Aml.Core.PublicTextReading.Digest;

public static partial class NewsDigests
{
    private static List<Mention> Mentions(SearchedText searched, int profileNames)
    {
        var (written, names, text) = (searched.Text, searched.Names.Take(profileNames).ToList(), searched.Text.Read);
        var surnames = names.Where(n => TextCharacters.IsCjk(n[0])).Select(AnonymisedForms.SurnameKey).ToHashSet(StringComparer.Ordinal);
        var found = new List<Mention>();
        var shown = names.Where(n => text.Contains(n, StringComparison.OrdinalIgnoreCase)).Select(n => written.FirstWriting(n) ?? n).FirstOrDefault();
        var own = SearchedNameForms.Mentions(text, names).Where(o => !NameOccurrences.GoesOnAsLongerName(text, o.End - o.Start, o.Start))
            .GroupBy(o => text[o.Start..o.End], StringComparer.OrdinalIgnoreCase).SelectMany(g => g.Take(Mention.MaxPerName));
        found.AddRange(own.Select(o => new Mention(o.Start, o.End - o.Start, ProfileKey, shown ?? text[o.Start..o.End], NewsMatch.ProfileName, null)));
        foreach (var name in searched.Names.Skip(profileNames))
        {
            var profile = names.Contains(name, StringComparer.OrdinalIgnoreCase);
            var (key, first, match) = profile ? (ProfileKey, shown ?? name, NewsMatch.ProfileName) : (name, written.FirstWriting(name) ?? name, NewsMatch.OtherPerson);
            found.AddRange(NameOccurrences.Of(text, name).Take(Mention.MaxPerName).Select(at => new Mention(at, name.Length, key, first, match, null)));
        }
        found.AddRange(NativeNameForms.Anonymised().Matches(text).Select(m => AnonymisedForms.Anonymous(written, m, surnames)).OfType<Mention>().Take(MaxFound - found.Count));
        return AnonymisedForms.LinkAliases(OnePerPlace(written, found));
    }

    private static List<Mention> OnePerPlace(WrittenText text, List<Mention> found)
    {
        var covered = new bool[text.Read.Length];
        var kept = found.OrderByDescending(m => m.Length).ThenBy(m => m.At).Where(m => SearchedNameForms.Claims(covered, m.At, m.Length)).ToList();
        return [.. kept.OrderBy(m => m.At).Take(Mention.MaxMentions).Select(m => m.Role is null && NewsRoles.RoleBefore(text, m.At) is var (role, words) ? m with { Role = role, WrittenRole = words } : m)];
    }

    private static List<PlacedPerson> People(WrittenText text, List<Mention> mentions) =>
        mentions.GroupBy(m => m.Key, StringComparer.Ordinal)
            .OrderBy(g => ProfileFirst(g.First())).ThenBy(g => g.First().At)
            .Take(MaxPeople)
            .Select(g =>
            {
                var held = g.Where(m => m.Role is not null).DistinctBy(m => m.Role, StringComparer.Ordinal).ToList();
                var (roles, written) = (held.ConvertAll(m => m.Role!), held.ConvertAll(m => m.WrittenRole!));
                var identifiers = NewsIdentifiers.Read(text, g.Select(m => m.Name))
                    .Where(i => i.Kind != NewsIdentifierKind.Occupation || !roles.Contains(WrittenText.ForCues(i.Text!), StringComparer.Ordinal)).ToList();
                var name = (g.FirstOrDefault(m => !m.Anonymous) ?? g.First()).Name;
                var person = new NewsPerson(name, g.First().Match, written, NewsRoles.Party(roles), g.Count(), identifiers);
                return new PlacedPerson(person, [.. g.Select(m => new DocumentMention(m.At, m.Length))]);
            })
            .ToList();

    private static int ProfileFirst(Mention mention) => mention switch
    {
        { Key: ProfileKey } => 0,
        { Match: NewsMatch.ProfileSurname } => 1,
        _ => 2,
    };
}

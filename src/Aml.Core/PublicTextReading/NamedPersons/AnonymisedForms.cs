using System.Buffers;
using System.Text.RegularExpressions;
using Aml.Core.PublicTextReading.Sentences;
using Aml.Core.SharedKernel.Normalization.NameForms;
using Aml.Core.SharedKernel.TextCleaning;

namespace Aml.Core.PublicTextReading.NamedPersons;

internal static class AnonymisedForms
{
    internal static Mention? Anonymous(WrittenText text, Match m, HashSet<string> surnames)
    {
        var read = m.Groups["surname"];
        if (read.Length == 1 && !Surnames.IsCommonSurname(read.ValueSpan[0])) return null;
        if (!m.Groups["named"].Success && !StandsAlone(text.Read, m)) return null;
        var surname = SearchedText.Reading(text.Cut(read));
        return new(m.Index, m.Length, "~" + surname, text.Cut(m), surnames.Contains(SearchedText.NameKey(surname)) ? NewsMatch.ProfileSurname : NewsMatch.OtherPerson,
            AnonymousRole(m.Groups["kind"].Value), Anonymous: true);
    }

    internal static string SurnameKey(string name) => NativeNameForms.Surname(SearchedText.NameKey(name));

    internal static List<Mention> LinkAliases(List<Mention> kept)
    {
        var fullBySurname = kept.Where(m => !m.Anonymous && TextCharacters.IsCjk(m.Name[0]) && !m.Name.AsSpan().ContainsAny(Dots))
            .GroupBy(m => NativeNameForms.Surname(SearchedText.Reading(m.Name)), StringComparer.Ordinal)
            .ToDictionary(g => g.Key, g => g.DistinctBy(m => m.Key, StringComparer.Ordinal).ToList(), StringComparer.Ordinal);
        return kept.Select(m => m.Anonymous && fullBySurname.TryGetValue(m.Key[1..], out var full) && full.Count == 1
            ? m with { Key = full[0].Key, Match = full[0].Match }
            : m).ToList();
    }

    private static readonly SearchValues<char> Dots = SearchValues.Create(SharedKernel.TextCleaning.TextCharacters.NewsNameDots);

    private static string? AnonymousRole(string kind) => NewsRoles.AnonymousRoles.GetValueOrDefault(kind);

    private static bool StandsAlone(string text, Match m)
    {
        var before = m.Index > 0 ? text[m.Index - 1] : ' ';
        var after = m.Index + m.Length < text.Length ? text[m.Index + m.Length] : ' ';
        return (!TextCharacters.IsCjk(before) || NameCandidates.BeforeAnonymisedName.Contains(before, StringComparison.Ordinal))
            && (!TextCharacters.IsCjk(after) || NameCandidates.AfterName.Contains(after, StringComparison.Ordinal));
    }
}

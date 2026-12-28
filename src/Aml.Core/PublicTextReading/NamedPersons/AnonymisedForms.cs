using System.Buffers;
using System.Text.RegularExpressions;
using Aml.Core.SharedKernel.Normalization.NameForms;
using Aml.Core.SharedKernel.TextCleaning;

namespace Aml.Core.PublicTextReading.NamedPersons;

internal static class AnonymisedForms
{
    internal static Mention? Anonymous(string text, Match m, HashSet<string> surnames)
    {
        var surname = m.Groups["surname"].Value;
        if (surname.Length == 1 && !Surnames.IsCommonSurname(surname[0])) return null;
        if (!m.Groups["named"].Success && !StandsAlone(text, m)) return null;
        return new(m.Index, m.Length, "~" + surname, m.Value, surnames.Contains(surname) ? NewsMatch.ProfileSurname : NewsMatch.OtherPerson,
            AnonymousRole(m.Groups["kind"].Value), Anonymous: true);
    }

    internal static List<Mention> LinkAliases(List<Mention> kept)
    {
        var fullBySurname = kept.Where(m => !m.Anonymous && TextCharacters.IsCjk(m.Name[0]) && !m.Name.AsSpan().ContainsAny(Dots))
            .GroupBy(m => NativeNameForms.Surname(m.Name), StringComparer.Ordinal)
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

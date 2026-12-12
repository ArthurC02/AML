using System.Buffers;
using System.Text.RegularExpressions;
using Aml.Core.PublicTextReading.Stages;
using Aml.Core.SharedKernel.Normalization;
using Mention = Aml.Core.PublicTextReading.NewsDigests.Mention;

namespace Aml.Core.PublicTextReading;

/// <summary>The anonymised forms of a surname and the one full name each stands for (watchlist-and-adverse-information.md#news-digest).</summary>
internal static class AnonymisedForms
{
    internal static void AddAnonymous(List<Mention> found, string text, Match m, HashSet<string> surnames)
    {
        var surname = m.Groups["surname"].Value;
        if (surname.Length == 1 && !StageGlossary.CommonSurnames.Contains(surname[0], StringComparison.Ordinal)) return;
        if (!m.Groups["named"].Success && !StandsAlone(text, m)) return;
        found.Add(new(m.Index, m.Length, "~" + surname, m.Value, surnames.Contains(surname) ? NewsMatch.ProfileSurname : NewsMatch.OtherPerson,
            AnonymousRole(m.Groups["kind"].Value), Anonymous: true));
    }

    // 王男 is the person named in full with that surname only when exactly one is, as Taiwanese reporting splits them.
    internal static List<Mention> LinkAliases(List<Mention> kept)
    {
        var fullBySurname = kept.Where(m => !m.Anonymous && CjkText.IsCjk(m.Name[0]) && !m.Name.AsSpan().ContainsAny(Dots))
            .GroupBy(m => NativeNameForms.Surname(m.Name), StringComparer.Ordinal)
            .ToDictionary(g => g.Key, g => g.DistinctBy(m => m.Key, StringComparer.Ordinal).ToList(), StringComparer.Ordinal);
        return kept.Select(m => m.Anonymous && fullBySurname.TryGetValue(m.Key[1..], out var full) && full.Count == 1
            ? m with { Key = full[0].Key, Match = full[0].Match }
            : m).ToList();
    }

    private static readonly SearchValues<char> Dots = SearchValues.Create(SharedKernel.TextCharacters.NewsNameDots);

    private static string? AnonymousRole(string kind) => kind switch
    {
        "嫌" or "嫌犯" or "嫌疑人" => "嫌犯",
        "被告" => "被告",
        "董" or "董事長" => "董事長",
        "負責人" => "負責人",
        "員警" => "員警",
        _ => null,
    };

    // 王男 and 王嫌 are names only standing alone: not inside a word (主張男女), followed by what follows a name.
    private static bool StandsAlone(string text, Match m)
    {
        var before = m.Index > 0 ? text[m.Index - 1] : ' ';
        var after = m.Index + m.Length < text.Length ? text[m.Index + m.Length] : ' ';
        return (!CjkText.IsCjk(before) || "與和及將由對向讓名的".Contains(before, StringComparison.Ordinal))
            && (!CjkText.IsCjk(after) || NameCandidates.AfterName.Contains(after, StringComparison.Ordinal));
    }
}

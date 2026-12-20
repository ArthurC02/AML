using Aml.Core.PublicTextReading.NamedPersons;
using Aml.Core.PublicTextReading.NewsModels.Asking;
using Aml.Core.PublicTextReading.NewsModels.Asking.Questions;
using Aml.Core.SharedKernel.Normalization;
using Aml.Core.SharedKernel.Normalization.NameForms;
using static Aml.Core.PublicTextReading.NewsModels.Asking.Questions.TaggedEntity;

namespace Aml.Core.PublicTextReading.NewsModels.Corrections;

internal static class TaggedEntities
{
    internal static IReadOnlyList<TaggedEntity> Entities(string text, IReadOnlyList<TaggedSpan> spans)
    {
        var found = spans.Where(s => s.Length > 1 && s.Start >= 0 && s.Start + s.Length <= text.Length)
            .Select(s => (Name: Clean(text.Substring(s.Start, s.Length), IsOrganisation(s.Role)), s.Role))
            .Where(s => s.Name.Length > 1 && !(IsOrganisation(s.Role) && s.Name.EndsWith(CorrectionText.HouseholdMark)))
            .ToList();
        var canonical = Canonical(found);
        // The role is the majority over all mentions of all forms.
        string Named(string key, IEnumerable<string> forms) => forms.Distinct(StringComparer.Ordinal).Count(f => CjkText.MaskedForm(f) == CjkText.MaskedForm(key)) > 1 ? CjkText.MaskedForm(key) : key;
        return found.Where(s => canonical[s.Name] is not null)
            .GroupBy(s => canonical[s.Name]!, StringComparer.Ordinal)
            .Select(g => new TaggedEntity(Named(g.Key, g.Select(s => s.Name)), g.Select(s => s.Name).Distinct(StringComparer.Ordinal).ToList(),
                g.GroupBy(s => s.Role, StringComparer.Ordinal).OrderByDescending(r => r.Count()).First().Key, g.Count()))
            .ToList();
    }

    // Each name maps to the entity it is a form of; null drops it. The steps run in this order, each reading the map so far.
    private static Dictionary<string, string?> Canonical(List<(string Name, string Role)> found)
    {
        var names = found.Select(s => s.Name).Distinct(StringComparer.Ordinal).ToList();
        var kind = names.ToDictionary(n => n, n => IsOrganisation(found.First(s => s.Name == n).Role), StringComparer.Ordinal);
        var people = names.Where(n => !kind[n]).ToList();
        var wellFormed = people.Where(WellFormed).ToList();
        var canonical = new Dictionary<string, string?>(StringComparer.Ordinal);
        MapShorterReadings(wellFormed, canonical);
        MapPieces(people, wellFormed, canonical);
        MapOtherShapes(people, wellFormed, canonical);
        foreach (var (n, first) in people.Where(n => canonical[n] == n).GroupBy(CjkText.MaskedForm, StringComparer.Ordinal).SelectMany(g => g.Skip(1), (g, n) => (n, g.First())))
            canonical[n] = first;
        MapAnonymised(found, people, canonical);
        foreach (var n in names.Where(n => kind[n])) canonical[n] = Organisation(n, names.Where(o => kind[o]).ToList());
        MapBareRoles(found, people, canonical);
        foreach (var n in names) canonical[n] = Root(canonical, n);
        return canonical;
    }

    // 王明 in 王明華 is usually another reading, unless the third character is one the rule digest cuts after a name, or 犯.
    private static void MapShorterReadings(List<string> wellFormed, Dictionary<string, string?> canonical)
    {
        foreach (var n in wellFormed)
        {
            var inside = wellFormed.Where(o => o.Length < n.Length && n.Contains(o, StringComparison.Ordinal)
                && (o.Length >= 3 || (n.Length == 3 && n.StartsWith(o, StringComparison.Ordinal) && (n[2] == CorrectionText.OffenderMark || NameCandidates.AfterName.Contains(n[2], StringComparison.Ordinal))))).ToList();
            canonical[n] = inside.Count == 1 ? inside[0] : n;
        }
    }

    // A two-character piece of a longer span (莫伊 in 阿莫伊斯達) is not its name.
    private static void MapPieces(List<string> people, List<string> wellFormed, Dictionary<string, string?> canonical)
    {
        foreach (var n in people.Except(wellFormed))
        {
            var related = wellFormed.Where(o => o.Contains(n, StringComparison.Ordinal) || (o.Length >= 3 && n.Contains(o, StringComparison.Ordinal)))
                .Select(o => canonical[o]!).Distinct(StringComparer.Ordinal).ToList();
            canonical[n] = related.Count switch { 0 => n, 1 => related[0], _ => null };
        }
    }

    // A name of another shape (transliterated, lettered, Latin) anchors a shorter span inside exactly one such name. The
    // names are chosen before the first is mapped, each still its own then.
    private static void MapOtherShapes(List<string> people, List<string> wellFormed, Dictionary<string, string?> canonical)
    {
        foreach (var n in people.Where(n => canonical[n] == n).OrderBy(n => n.Length))
        {
            var longer = people.Where(o => o.Length > n.Length && !wellFormed.Contains(o) && canonical[o] == o && o.Contains(n, StringComparison.Ordinal)).ToList();
            canonical[n] = longer.Count == 1 ? longer[0] : n;
        }
    }

    // 王男, 王嫌 are the one person of that surname and role written by name, as the rule digest links them.
    private static void MapAnonymised(List<(string Name, string Role)> found, List<string> people, Dictionary<string, string?> canonical)
    {
        foreach (var n in people.Where(n => canonical[n] == n && NativeNameForms.AnonymisedSurname(n) is not null).ToList())
        {
            var full = people.Where(o => canonical[o] == o && NativeNameForms.AnonymisedSurname(o) is null && !BareRoles.ContainsKey(o)
                && CjkText.IsCjk(o[0]) && NativeNameForms.Surname(o) == NativeNameForms.AnonymisedSurname(n) && MajorityRole(found, o) == MajorityRole(found, n)).ToList();
            canonical[n] = full.Count == 1 ? full[0] : n;
        }
    }

    // A bare role word (被告) is the one person of that party, else dropped.
    private static void MapBareRoles(List<(string Name, string Role)> found, List<string> people, Dictionary<string, string?> canonical)
    {
        foreach (var n in people.Where(n => BareRoles.TryGetValue(n, out _)))
        {
            var party = BareRoles[n];
            var only = people.Where(o => canonical[o] == o && !BareRoles.ContainsKey(o) && MajorityRole(found, o) == party).ToList();
            canonical[n] = only.Count == 1 ? only[0] : null;
        }
    }

    private static string MajorityRole(List<(string Name, string Role)> found, string n) =>
        found.Where(s => s.Name == n).GroupBy(s => s.Role, StringComparer.Ordinal).OrderByDescending(r => r.Count()).First().Key;

    // The end of the name's chain of forms; a chain that comes back to the name ends at it.
    private static string? Root(Dictionary<string, string?> canonical, string n)
    {
        var c = canonical[n];
        while (c is not null && c != n && canonical[c] != c) c = canonical[c];
        return c;
    }

    private static string Clean(string name, bool organisation)
    {
        name = name.Trim().Trim(Enclosing).Trim();
        return organisation ? name : WithoutRoleWord(name);
    }

    private static string WithoutRoleWord(string name)
    {
        var i = 0;
        while (i < RoleWords.Length && !LeadsName(RoleWords[i], name)) i++;
        return i < RoleWords.Length ? name[RoleWords[i].Length..] : name;
    }

    // A role word written before a name of at least two characters.
    private static bool LeadsName(string role, string name) => name.Length - role.Length >= 2 && name.StartsWith(role, StringComparison.Ordinal);

    private static readonly char[] Enclosing = ['「', '」', '『', '』', '“', '”', '"', '\'', '(', ')', '（', '）', '〈', '〉', '《', '》', '[', ']', '【', '】'];
    private static readonly Dictionary<string, string> BareRoles = new(StringComparer.Ordinal)
    {
        ["被告"] = "PER-Suspect",
        ["被告人"] = "PER-Suspect",
        ["共同被告"] = "PER-Suspect",
        ["同案被告"] = "PER-Suspect",
        ["嫌犯"] = "PER-Suspect",
        ["犯嫌"] = "PER-Suspect",
        ["嫌疑人"] = "PER-Suspect",
        ["上訴人"] = "PER-Suspect",
        ["受刑人"] = "PER-Suspect",
        ["抗告人"] = "PER-Suspect",
        ["再抗告人"] = "PER-Suspect",
        ["被上訴人"] = "PER-Suspect",
        ["告訴人"] = "PER-Victim",
        ["被害人"] = "PER-Victim",
    };

    private static readonly string[] RoleWords = ["共同被告", "被告人", "上訴人", "被害人", "告訴人", "嫌疑人", "被告", "嫌犯", "犯嫌", "證人"];

    private static string Organisation(string n, List<string> organisations)
    {
        var longer = organisations.Where(o => o.Length > n.Length && o.Contains(n, StringComparison.Ordinal)).ToList();
        return longer.Count == 1 ? longer[0] : n;
    }

    private static bool WellFormed(string n) =>
        n.Length is >= 2 and <= 4 && n.All(CjkText.IsCjk) && Surnames.IsCommonSurname(n[0]);

    // No tagged person has a Profile name, but exactly one has a form holding or held by one written in the text (the
    // tagger cut it short or took a word too many): that person is the Profile person, the written names their forms.
    internal static void TakeWrittenProfileName(string text, List<TaggedEntity> tagged, IReadOnlyList<string> profileNames)
    {
        var written = profileNames.Where(n => n.Length > 1 && text.Contains(n, StringComparison.Ordinal)).Distinct().OrderByDescending(n => n.Length).ToList();
        if (written.Count == 0 || tagged.Exists(e => e.Forms.Any(f => profileNames.Contains(f, StringComparer.OrdinalIgnoreCase)))) return;
        var close = tagged.Where(e => !IsOrganisation(e.Role) && e.Forms.Any(f => written.Exists(n => Same(f, n)))).ToList();
        if (close.Count != 1) return;
        tagged[tagged.IndexOf(close[0])] = close[0] with { Name = written[0].Length > close[0].Name.Length ? written[0] : close[0].Name, Forms = [.. written.Union(close[0].Forms)] };
    }

    // One holds the other, but a two-character name is not the same as a three-character one holding it.
    private static bool Same(string a, string b) => a.Length <= b.Length ? b.Contains(a, StringComparison.Ordinal) && !(a.Length == 2 && b.Length == 3) : Same(b, a);
}

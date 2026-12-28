using Aml.Core.PublicTextReading.NewsModels.Asking.Questions;
using System.Text.Json;
using Aml.Core.IdentityAdjudication.DecisionOrder;
using Aml.Core.IdentityAdjudication.MatchWeights;
using Aml.Core.PartiesAndLists.Profiles;
using Aml.Core.PublicTextReading.Identifiers;
using Aml.Core.PublicTextReading.NewsModels.Asking;
using Aml.Core.PublicTextReading.NewsModels.Corrections;
using Aml.Core.SharedKernel;
using Aml.Core.SharedKernel.Ids;

internal static class TextReview
{
    internal static void Stated(List<Doc> docs)
    {
        var c = new SortedDictionary<string, int>();
        foreach (var (d, p) in Suspects(docs)) Compare(d, p, c);
        foreach (var (k, v) in c) Console.WriteLine($"  {k}: {v}");
    }
    internal static IEnumerable<(Doc, Person)> Suspects(List<Doc> docs) =>
        docs.SelectMany(d => d.People.Where(p => p.Role.StartsWith("PER-") && p.Party == "Suspect"), (d, p) => (d, p));
    private static Gender? Sex(string value)
    {
        if (value.Contains('男')) return Gender.Male;
        return value.Contains('女') ? Gender.Female : null;
    }
    static Aml.Core.PartiesAndLists.Parties.ScreenedSubject Subj(IReadOnlyList<string> names, Aml.Core.SharedKernel.Gender? g, Aml.Core.SharedKernel.Dates.PartialDate? dob) =>
        new(Aml.Core.PartiesAndLists.Parties.SubjectRole.Customer, null, names, g, dob, ["TW"], null, null, null, null, [], []);
    private static void Compare(Doc d, Person p, SortedDictionary<string, int> c)
    {
        void Count(string k) => c[k] = c.GetValueOrDefault(k) + 1;
        var profile = new SourceProfile(ProfileKey.Of("DJ:1"), null, p.Forms.ToList(), [], ["TW"], [], [], [], [], [], null, [], []);
        var news = new NewsItem(null, "", null, null, d.Text);
        string Show(EvidenceGroup group, Gender? sex, Aml.Core.SharedKernel.Dates.PartialDate? born) =>
            IdentityDecisionPolicy.Decide(new(Subj(profile.Names, sex, born), profile, [news], DateOnly.FromDateTime(DateTime.UtcNow)), IdentityRules.Default).Evidence.GetValueOrDefault(group) is { } e
                ? $"{e.Direction} {e.Detail ?? e.Status.ToString()} {e.Strength}" : "no reading";
        var births = (p.Descriptors ?? []).Where(x => x.Kind == "BIRTH_DATE").Select(x => NewsBirthDates.Parse(x.Text)).OfType<Aml.Core.SharedKernel.Dates.PartialDate>().OrderByDescending(x => x.Precision).ToList();
        if ((p.Descriptors ?? []).Any(x => x.Kind == "BIRTH_DATE") && births.Count == 0) Count("birth: gold text not parsed");
        if (births.Count > 0)
        {
            var b = births[0];
            Count("birth, same person:  " + Show(EvidenceGroup.StatedBirthDate, null, b));
            Count("birth, other person: " + Show(EvidenceGroup.StatedBirthDate, null, b with { Year = b.Year + 7 }));
        }
        var gs = (p.Descriptors ?? []).Where(x => x.Kind == "GENDER").Select(x => Sex(x.Text)).OfType<Gender>().Distinct().ToList();
        if (gs.Count == 1)
        {
            Count("gender, same person:  " + Show(EvidenceGroup.StatedGender, gs[0], null));
            Count("gender, other person: " + Show(EvidenceGroup.StatedGender, gs[0] == Gender.Male ? Gender.Female : Gender.Male, null));
        }
    }
    internal static void Fragments(List<Doc> docs, string cacheRoot, string split)
    {
        var cache = File.ReadLines(Path.Combine(cacheRoot, $"tags-{split}.jsonl")).Select(l => JsonSerializer.Deserialize<TagCache>(l, Json.Options)!).ToDictionary(t => t.Doc);
        var c = new SortedDictionary<string, int>();
        foreach (var d in docs) Inspect(d, cache, c);
        foreach (var (k, n) in c) Console.WriteLine($"{n,5} {k}");
    }
    private static void Inspect(Doc d, Dictionary<string, TagCache> cache, SortedDictionary<string, int> c)
    {
        void Count(string k) => c[k] = c.GetValueOrDefault(k) + 1;
        var spans = cache[d.Name].Spans.Select(s => new TaggedSpan(s[0], s[1], cache[d.Name].Roles[s[2]])).ToList();
        var ents = TaggedEntities.Entities(d.Text, spans);
        var matched = ents.Select(e => e.Forms.Select(f => d.FormOwners.GetValueOrDefault(f)).FirstOrDefault(x => x is not null)).ToList();
        var matchedIds = matched.OfType<string>().ToHashSet();
        foreach (var (e, m) in ents.Zip(matched)) Check(e, m);

        void Check(TaggedEntity e, string? m)
        {
            var kind = e.Role.StartsWith("ORG-") ? "ORG" : "PER";
            if (m is not null) { Count($"{kind} matched"); return; }
            var rel = d.People.Where(p => p.Forms.Any(g => e.Forms.Any(f => f.Contains(g) || g.Contains(f)))).ToList();
            if (rel.Count == 0) { Count($"{kind} unmatched, overlaps no annotated person"); return; }
            var p0 = rel[0];
            var shape = e.Forms.Any(f => p0.Forms.Any(g => g.Contains(f))) ? "inside a mention" : "holds a mention";
            Count($"{kind} unmatched, {shape} of {(rel.Count == 1 ? "one" : "several")} person(s); that person {(matchedIds.Contains(p0.Id) ? "IS" : "is NOT")} matched by another entity; gold role {p0.Role[..3]}");
        }
    }
}

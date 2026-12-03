using Aml.Core.Retrieval;
using Aml.Core.Subjects;
using Aml.Infra.Txt;

namespace Aml.MatchEval;

internal static class FunnelData
{
    internal static FunnelPopulation World(int cases, int profiles, int seed, string? tablePath = null)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(cases);
        ArgumentOutOfRangeException.ThrowIfLessThan(profiles, cases);
        return Generate(cases, profiles, seed, LoadTable(tablePath), null);
    }

    internal static System.Text.Json.Nodes.JsonObject LoadTable(string? tablePath)
    {
        var table = WorldComposition.Load(null);
        if (tablePath is not null)
            foreach (var (key, value) in WorldComposition.Load(tablePath))
            {
                if (!table.ContainsKey(key) || value is null) throw new InvalidDataException("Unknown world distribution.");
                table[key] = value.DeepClone();
            }
        return table;
    }

    internal static FunnelPopulation Generate(int cases, int profiles, int seed, System.Text.Json.Nodes.JsonObject table,
        PopulationWorld.Sampler? population, bool additional = false, bool independentBackground = false, bool caseStudy = false, bool corrected = false)
    {
        var rng = new Random(seed);
        var list = new List<SourceProfile>(additional ? checked(cases + profiles) : profiles);
        var queries = new List<FunnelQuery>(cases);
        var attachments = caseStudy ? new Dictionary<string, (string, CandidateRow?)>() : null;
        var news = new Dictionary<string, IReadOnlyList<NewsItem>>(StringComparer.Ordinal);
        var facts = corrected ? new Dictionary<string, PersonFacts>() : null;
        var bankLists = new Random(seed ^ 0x37b29);
        foreach (var plan in MatchEval.World.Schedule(table, cases, 0.05m, rng))
        {
            var c = MatchEval.World.Generate(plan, rng, table, population);
            var input = Add(c, plan.List);
            var own = input.Profiles.Values.OrderBy(p => p.ProfileKey, StringComparer.Ordinal)
                .Zip(c.Truth).ToDictionary(pair => pair.First.ProfileKey, pair => pair.Second, StringComparer.Ordinal);
            if (caseStudy && bankLists.Next(10) == 0)
            {
                // A second supplied list record may refer to the same person. Use its own source material.
                string secondList = plan.List == "Sanction" ? "News" : "Sanction";
                var supplied = new WorldCase(c.Customer, [c.Profiles[0] with { Narrative = null }], [c.Truth[0]]);
                var extra = Add(supplied, secondList);
                own.Add(extra.Profiles.Values.Single().ProfileKey, supplied.Truth[0]);
            }
            queries.Add(new(input.Subject, plan.Kind, plan.List, plan.Edge, own, c.Customer.HanStyle));
        }
        if (!additional && list.Count > profiles)
            throw new ArgumentException($"profiles must accommodate the {list.Count} case Profiles.");
        if (independentBackground) rng = new Random(seed ^ 0x3071CFE);
        var templates = new Dictionary<string, PopulationWorld.BackgroundTemplate>(StringComparer.Ordinal);
        foreach (var category in WorldComposition.Allocate(additional ? profiles : profiles - list.Count, table["lists"]!.AsObject()))
        {
            if (population is null) Add(WorldOrdinary.Generate("same-record", category, rng, table), category);
            else
            {
                if (!templates.TryGetValue(category, out var template))
                    templates.Add(category, template = PopulationWorld.BackgroundTemplate.For(category));
                var background = WorldOrdinary.PopulationBackground(category, rng, table, population);
                list.Add(PopulationWorld.Background(background, list.Count + 1, template, news, independentBackground));
                facts?.Add(list[^1].ProfileKey, new(background.PersonBirth, background.HanStyle, background.PersonBirth, background.Person));
                attachments?.Add(list[^1].ProfileKey, (category, null));
            }
        }
        return new(list, queries, News: news, Attachments: attachments, Facts: facts);

        CaseInput Add(WorldCase c, string category)
        {
            var input = TxtCaseReader.ReadFiles(WorldExport.Files(c, category, list.Count, independentBackground));
            if (input.Profiles.Count != c.Truth.Length) throw new InvalidDataException("Incomplete funnel Case.");
            if (facts != null)
                for (int i = 0; i < c.Profiles.Length; i++)
                {
                    var key = ProfileKeys.KeyOf((list.Count + i + 1).ToString("D6", System.Globalization.CultureInfo.InvariantCulture));
                    var person = c.Truth[i] == true ? c.Customer : c.Profiles[i];
                    var profile = c.Profiles[i];
                    facts.Add(key, new(person.PersonBirth, profile.HanStyle, profile.PersonBirth, profile.Entity ? null : profile.Person));
                }
            list.AddRange(input.Profiles.Values);
            if (attachments != null)
                foreach (var row in input.Rows) attachments.Add(ProfileKeys.KeyOf(row.ProfileId), (category, row));
            foreach (var (id, items) in input.NewsByProfileId) news.Add(ProfileKeys.KeyOf(id), items);
            return input;
        }
    }
}

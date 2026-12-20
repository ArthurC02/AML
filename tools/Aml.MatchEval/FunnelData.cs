using Aml.Core.Cases;
using Aml.Core.PartiesAndLists;
using Aml.Core.PartiesAndLists.Profiles;
using Aml.Core.PartiesAndLists.Retrieval;
using Aml.Core.SharedKernel.Ids;
using Aml.Infra.Cases.Txt;

namespace Aml.MatchEval;

internal static class FunnelData
{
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
        PopulationWorld.Sampler? population)
    {
        var rng = new Random(seed);
        var list = new List<SourceProfile>(population != null ? checked(cases + profiles) : profiles);
        var queries = new List<FunnelQuery>(cases);
        var attachments = new Dictionary<string, (string, CandidateRow?)>();
        var news = new Dictionary<string, IReadOnlyList<NewsItem>>(StringComparer.Ordinal);
        var facts = new Dictionary<string, PersonFacts>();
        var bankLists = new Random(seed ^ 0x37b29);
        foreach (var plan in MatchEval.World.Schedule(table, cases, 0.05m, rng))
        {
            var c = MatchEval.World.Generate(plan, rng, table, population);
            var input = Add(c, plan.List);
            var own = input.Profiles.Values.OrderBy(p => p.ProfileKey)
                .Zip(c.Truth).ToDictionary(pair => pair.First.ProfileKey.ToString(), pair => pair.Second, StringComparer.Ordinal);
            if (bankLists.Next(10) == 0)
            {
                // A second supplied list record may refer to the same person. Use its own source material.
                string secondList = plan.List == "Sanction" ? "News" : "Sanction";
                var supplied = new WorldCase(c.Customer, [c.Profiles[0] with { Narrative = null }], [c.Truth[0]]);
                var extra = Add(supplied, secondList);
                own.Add(extra.Profiles.Values.Single().ProfileKey.ToString(), supplied.Truth[0]);
            }
            queries.Add(new(input.Subject, plan.Kind, plan.Edge, own));
        }
        if (population == null && list.Count > profiles)
            throw new ArgumentException($"profiles must accommodate the {list.Count} case Profiles.");
        rng = new Random(seed ^ 0x3071CFE);
        var templates = new Dictionary<string, PopulationWorld.BackgroundTemplate>(StringComparer.Ordinal);
        foreach (var category in WorldComposition.Allocate(population != null ? profiles : profiles - list.Count, table["lists"]!.AsObject()))
        {
            if (population is null) Add(WorldOrdinary.Generate("same-record", category, rng, table), category);
            else
            {
                if (!templates.TryGetValue(category, out var template))
                    templates.Add(category, template = PopulationWorld.BackgroundTemplate.For(category));
                var background = WorldOrdinary.PopulationBackground(category, rng, table, population);
                list.Add(PopulationWorld.Background(background, list.Count + 1, template, news));
                facts.Add(list[^1].ProfileKey.ToString(), new(background.PersonBirth, background.HanStyle, background.PersonFemale));
                attachments.Add(list[^1].ProfileKey.ToString(), (category, null));
            }
        }
        return new(list, queries, News: news, Attachments: attachments, Facts: facts);

        CaseInput Add(WorldCase c, string category)
        {
            var input = TxtCaseReader.ReadFiles(WorldExport.Files(c, category, list.Count));
            if (input.Profiles.Count != c.Truth.Length) throw new InvalidDataException("Incomplete funnel Case.");
            for (int i = 0; i < c.Profiles.Length; i++)
            {
                var key = ProfileKey.Of((list.Count + i + 1).ToString("D6", System.Globalization.CultureInfo.InvariantCulture)).ToString();
                var person = c.Truth[i] == true ? c.Customer : c.Profiles[i];
                var profile = c.Profiles[i];
                facts.Add(key, new(person.PersonBirth, profile.HanStyle, person.PersonFemale));
            }
            list.AddRange(input.Profiles.Values);
            foreach (var row in input.Rows) attachments.Add(ProfileKey.Of(row.ProfileId).ToString(), (category, row));
            foreach (var (id, items) in input.NewsByProfileId) news.Add(ProfileKey.Of(id).ToString(), items);
            return input;
        }
    }
}

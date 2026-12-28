using Aml.Core.Cases;
using Aml.Core.PartiesAndLists.Profiles;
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

    internal static FunnelPopulation Generate(PopulationWorld.Settings settings, System.Text.Json.Nodes.JsonObject table,
        PopulationWorld.Sampler? population) => new Population(settings, table, population).Build();

    private sealed class Population(PopulationWorld.Settings settings, System.Text.Json.Nodes.JsonObject table,
        PopulationWorld.Sampler? population)
    {
        private readonly List<SourceProfile> list = new(population != null ? checked(settings.Cases + settings.Profiles) : settings.Profiles);
        private readonly List<FunnelQuery> queries = new(settings.Cases);
        private readonly Dictionary<string, CaseAttachment> attachments = new();
        private readonly Dictionary<string, IReadOnlyList<NewsItem>> news = new(StringComparer.Ordinal);
        private readonly Dictionary<string, PersonFacts> facts = new();
        private readonly Random bankLists = new(settings.Seed ^ 0x37b29);
        private readonly Dictionary<string, PopulationWorld.BackgroundTemplate> templates = new(StringComparer.Ordinal);

        internal FunnelPopulation Build()
        {
            var cases = settings.Cases;
            var profiles = settings.Profiles;
            var rng = new Random(settings.Seed);
            foreach (var plan in MatchEval.World.Schedule(table, cases, 0.05m, rng))
                AddQuery(plan, rng);
            if (population == null && list.Count > profiles)
                throw new ArgumentException($"profiles must accommodate the {list.Count} case Profiles.");
            rng = new Random(settings.Seed ^ 0x3071CFE);
            foreach (var category in WorldComposition.Allocate(population != null ? profiles : profiles - list.Count, table["lists"]!.AsObject()))
                AddBackground(category, rng);
            return new(list, queries, News: news, Attachments: attachments, Facts: facts);
        }

        private void AddQuery(World.Plan plan, Random rng)
        {
            var c = MatchEval.World.Generate(plan, rng, table, population);
            var input = Add(c, plan.List);
            var own = input.Profiles.Values.OrderBy(p => p.ProfileKey)
                .Zip(c.Truth).ToDictionary(pair => pair.First.ProfileKey.ToString(), pair => pair.Second, StringComparer.Ordinal);
            if (bankLists.Next(10) == 0)
            {
                string secondList = plan.List == "Sanction" ? "News" : "Sanction";
                var supplied = new WorldCase(c.Customer, [c.Profiles[0] with { Narrative = null }], [c.Truth[0]]);
                var extra = Add(supplied, secondList);
                own.Add(extra.Profiles.Values.Single().ProfileKey.ToString(), supplied.Truth[0]);
            }
            queries.Add(new(input.Subject, plan.Kind, plan.Edge, own));
        }

        private void AddBackground(string category, Random rng)
        {
            if (population is null) Add(WorldOrdinary.Generate(new("same-record", category, table, null), rng), category);
            else
            {
                if (!templates.TryGetValue(category, out var template))
                    templates.Add(category, template = PopulationWorld.BackgroundTemplate.For(category));
                var background = WorldOrdinary.PopulationBackground(category, rng, new(table, population));
                list.Add(PopulationWorld.Background(background, list.Count + 1, template, news));
                facts.Add(list[^1].ProfileKey.ToString(), new(background.PersonBirth, background.HanStyle, background.PersonFemale));
                attachments.Add(list[^1].ProfileKey.ToString(), new(category, null));
            }
        }

        private CaseInput Add(WorldCase c, string category)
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
            foreach (var row in input.Rows) attachments.Add(ProfileKey.Of(row.ProfileId).ToString(), new(category, row));
            foreach (var (id, items) in input.NewsByProfileId) news.Add(ProfileKey.Of(id).ToString(), items);
            return input;
        }
    }
}

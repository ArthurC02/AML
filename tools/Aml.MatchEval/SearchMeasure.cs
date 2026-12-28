using System.Globalization;
using Aml.Core.PartiesAndLists;
using Aml.Core.PartiesAndLists.Parties;
using Aml.Core.PartiesAndLists.Profiles;
using Aml.Core.PartiesAndLists.Retrieval;
using Aml.Core.SharedKernel.Ids;
using Aml.Infra.Cases.Txt;
using Aml.Tests.Synthetic;

namespace Aml.MatchEval;

using Variant = (string Kind, string Hold, int Draws, Func<ProbeName, Random, string?> Q);

internal static partial class SearchMeasure
{
    private sealed record Target(string Key, ProbeName ProbeName);
    private sealed record Row(string Density, string Kind, int Queries, int SearchFound, double? SearchShare, int CandidatesFound, double? CandidatesShare);
    private static readonly Dictionary<char, NameCharacter> Surnames = Characters(SearchNameTables.SurnamesA.Concat(SearchNameTables.SurnamesExtra));
    private static readonly Dictionary<char, NameCharacter> Given = Characters(SearchNameTables.MaleA.Concat(SearchNameTables.FemaleA).Concat(SearchNameTables.GivenExtra));

    private static Dictionary<char, NameCharacter> Characters(IEnumerable<NameCharacter> entries) =>
        entries.SelectMany(c => new[] { (c.Hant[0], c), (c.Hans[0], c) }).GroupBy(x => x.Item1).ToDictionary(g => g.Key, g => g.First().c);

    private static ProbeName? Parse(string name) =>
        name.Length >= 2 && Surnames.TryGetValue(name[0], out var surname) && name.Skip(1).All(Given.ContainsKey)
            ? new ProbeName(surname, [.. name.Skip(1).Select(c => Given[c])]) : null;

    private static SourceProfile Profile(string key, IReadOnlyList<string> names) =>
        new(ProfileKey.Of(key), null, names, [], [], [], [], [], [], [], null, [], []);

    public static object Run(IReadOnlyDictionary<string, string> options)
    {
        int Argument(string key, int fallback) => options.TryGetValue(key, out var value)
            ? int.Parse(value, CultureInfo.InvariantCulture) : fallback;
        int size = Argument("profiles", 20000), count = Argument("targets", 400), seed = Argument("seed", 20261202), top = Argument("top", 10);
        if (size <= 0 || count <= 0 || count > size || top <= 0) throw new ArgumentException("Require 0 < targets <= profiles and top > 0.");
        return new Measurement(new(size, count, seed, top)).Execute();
    }

    private sealed record Settings(int Size, int Count, int Seed, int Top);

    private sealed class Measurement(Settings settings)
    {
        private readonly Dictionary<string, SourceProfile> fixtures = new(StringComparer.Ordinal);
        private readonly Dictionary<string, string[]> pairs = new(StringComparer.Ordinal);
        private readonly List<Target> targets = [];
        private readonly List<Row> rows = [];
        private int syntheticTargets;

        public object Execute()
        {
            var (size, count, seed, top) = settings;
            foreach (var (prefix, cases) in new (string, IReadOnlyList<SyntheticCase>)[] {
                ("G", SyntheticCaseGenerator.Generate()), ("A", SyntheticCaseGenerator.Adversarial()), ("R", SyntheticCaseGenerator.RealShape().Select(c => c.Case).ToArray()) })
                foreach (var item in cases) AddFixture(prefix, item);
            SelectTargets(count);
            FillTargets(count);
            var keys = targets.Select(t => t.Key).ToHashSet(StringComparer.Ordinal);
            var other = fixtures.Values.Where(p => !keys.Contains(p.ProfileKey.ToString())).Take(size - syntheticTargets).ToArray();
            foreach (var heavy in new[] { true, false })
            {
                var background = other.Concat(Distractors(!heavy, size - syntheticTargets - other.Length, seed)).ToArray();
                Natural(heavy, background);
                foreach (var group in Kinds.GroupBy(k => k.Hold)) Variants(heavy, background, group);
            }
            return new { baseProfiles = size, indexedWithProbes = size + count - syntheticTargets, targets = count, syntheticTargets, seed, top, rows };
        }

        private void AddFixture(string prefix, SyntheticCase item)
        {
            var input = TxtCaseReader.ReadFiles(item.Files);
            foreach (var truth in item.Candidates)
            {
                if (!input.Profiles.TryGetValue(new(truth.ProfileKey), out var p) && !input.Profiles.TryGetValue(new(truth.ProfileId), out p)) continue;
                var key = "DJ:" + prefix + p.ProfileKey.Id;
                fixtures[key] = Profile(key, p.Names);
                if (truth.SamePerson) pairs.TryAdd(key, [.. input.Subject.Names]);
            }
        }

        private void SelectTargets(int count)
        {
            foreach (var (key, names) in pairs)
            {
                var cjk = names.FirstOrDefault(n => n.Length >= 2 && n[0] > 0x2e80);
                if (cjk is not null && Parse(cjk) is { } person) targets.Add(new(key, person));
                if (targets.Count == count) break;
            }
            syntheticTargets = targets.Count;
        }

        private void FillTargets(int count)
        {
            var random = new Random(unchecked(settings.Seed - 6));
            for (int i = 0; targets.Count < count; i++)
            {
                var pool = random.Next(2) == 0 ? SearchNameTables.MaleA : SearchNameTables.FemaleA;
                var given = ProbeName.GivenPair(pool, random);
                targets.Add(new($"DJ:P{i:0000}", new(SearchNameTables.SurnamesA[random.Next(SearchNameTables.SurnamesA.Length)], given)));
            }
        }

        private void Natural(bool heavy, SourceProfile[] background)
        {
            var natural = targets.Take(syntheticTargets).Select(t => fixtures[t.Key]);
            var naturalIndex = new ProfileIndex(background.Concat(natural));
            var naturalProbes = targets.Take(syntheticTargets).Select(target => pairs[target.Key].Select(name =>
                (Han: name.Any(c => c is >= '㐀' and <= '鿿'),
                 Search: naturalIndex.Search(name, settings.Top).Any(c => c.ProfileKey.ToString() == target.Key),
                 Candidates: ListSearch.Candidates(naturalIndex, NameOnly(name), Aml.Core.IdentityAdjudication.DecisionOrder.IdentityDecisionPolicy.SearchIdentifications(NameOnly(name))).Any(c => c.ProfileKey.ToString() == target.Key))).ToArray()).ToArray();
            var forms = naturalProbes.SelectMany(q => q).ToArray();
            AddNatural(heavy, "natural: any of the case names", naturalProbes.Select(q => (q.Any(p => p.Search), q.Any(p => p.Candidates))));
            AddNatural(heavy, "natural: first listed name", naturalProbes.Select(q => (q[0].Search, q[0].Candidates)));
            AddNatural(heavy, "natural: every CJK name", forms.Where(q => q.Han).Select(q => (q.Search, q.Candidates)));
            AddNatural(heavy, "natural: every Latin name", forms.Where(q => !q.Han).Select(q => (q.Search, q.Candidates)));
        }

        private void AddNatural(bool heavy, string label, IEnumerable<(bool Search, bool Candidates)> readings)
        {
            var probes = readings.ToArray();
            var hits = probes.Count(p => p.Search);
            var candidates = probes.Count(p => p.Candidates);
            rows.Add(new(heavy ? "heavy" : "light", label, probes.Length, hits, Rate(hits, probes.Length),
                candidates, Rate(candidates, probes.Length)));
        }

        private void Variants(bool heavy, SourceProfile[] background, IGrouping<string, Variant> group)
        {
            var held = targets.Select((t, i) => Profile(t.Key, Holdings[group.Key](t.ProbeName, new Random(unchecked(settings.Seed + 1 + i)))));
            var index = new ProfileIndex(background.Concat(held));
            var queries = group.SelectMany(Queries).ToArray();
            var answers = queries.Select(q => q.Name).Distinct(StringComparer.Ordinal).AsParallel()
                .WithDegreeOfParallelism(Math.Min(8, Environment.ProcessorCount))
                .ToDictionary(q => q, q => (Search: index.Search(q, settings.Top).Select(c => c.ProfileKey.ToString()).ToHashSet(StringComparer.Ordinal),
                    Candidates: ListSearch.Candidates(index, NameOnly(q), Aml.Core.IdentityAdjudication.DecisionOrder.IdentityDecisionPolicy.SearchIdentifications(NameOnly(q))).Select(c => c.ProfileKey.ToString()).ToHashSet(StringComparer.Ordinal)), StringComparer.Ordinal);
            foreach (var kind in group)
            {
                var tested = queries.Where(q => q.Kind == kind.Kind).ToArray();
                int search = tested.Count(q => answers[q.Name].Search.Contains(q.Key));
                int candidates = tested.Count(q => answers[q.Name].Candidates.Contains(q.Key));
                rows.Add(new(heavy ? "heavy" : "light", kind.Kind, tested.Length, search, Rate(search, tested.Length),
                    candidates, Rate(candidates, tested.Length)));
            }
        }

        private IEnumerable<(string Kind, string Key, string Name)> Queries(Variant kind)
        {
            var draw = new Random(unchecked(settings.Seed + 1 + kind.Kind.Length * 31 + kind.Kind[0]));
            return from t in targets
                   from i in Enumerable.Range(0, kind.Draws)
                   let name = kind.Q(t.ProbeName, draw)
                   where name is not null
                   select (kind.Kind, t.Key, name);
        }
    }

    private static ScreenedSubject NameOnly(string name) =>
        new(SubjectRole.Customer, null, [name], null, null, [], null, null, null, null, [], []);

    private static double? Rate(int found, int total) => total == 0 ? null : (double)found / total;

    private static List<SourceProfile> Distractors(bool extended, int count, int seed)
    {
        var rng = new Random(seed + (extended ? 1 : 0));
        var surnames = extended ? SearchNameTables.SurnamesA.Concat(SearchNameTables.SurnamesExtra).ToArray() : SearchNameTables.SurnamesA;
        var weights = surnames.Select((_, i) => extended ? 1.0 / Math.Pow(i + 1, 0.9) : 1.0).ToArray();
        var totalWeight = weights.Sum();
        var allGiven = SearchNameTables.MaleA.Concat(SearchNameTables.FemaleA).Concat(SearchNameTables.GivenExtra).ToArray();
        var list = new List<SourceProfile>();
        for (var i = 0; i < count; i++)
        {
            var pool = rng.Next(2) == 0 ? SearchNameTables.MaleA : SearchNameTables.FemaleA;
            NameCharacter[] given;
            if (!extended) given = ProbeName.GivenPair(pool, rng);
            else if (rng.NextDouble() < 0.15) given = [allGiven[rng.Next(allGiven.Length)]];
            else given = ProbeName.GivenPair(allGiven, rng);
            var name = new ProbeName(DrawSurname(surnames, weights, rng.NextDouble() * totalWeight), given);
            list.Add(Profile($"DJ:X{i:000000}", Aliases(name, pool, rng)));
        }
        return list;
    }

    private static NameCharacter DrawSurname(NameCharacter[] surnames, double[] weights, double draw)
    {
        for (int i = 0; i < weights.Length; i++)
        {
            draw -= weights[i];
            if (draw <= 0) return surnames[i];
        }
        return surnames[^1];
    }

    private static List<string> Aliases(ProbeName name, NameCharacter[] pool, Random rng)
    {
        var completeness = rng.NextDouble();
        List<string> names;
        if (completeness < 0.15) names = [name.Latin(0, GivenFormat.Hyphen)];
        else if (completeness < 0.20) names = [name.Latin(1, GivenFormat.Joined)];
        else if (completeness < 0.30) names = [name.Hans, name.Latin(0, GivenFormat.Hyphen)];
        else if (completeness < 0.40)
        {
            var former = new ProbeName(name.Surname, ProbeName.GivenPair(pool, rng));
            names = [former.Hant, former.Latin(0, GivenFormat.Hyphen), name.Hant];
        }
        else names = [name.Hant, name.Latin(0, GivenFormat.Hyphen)];
        return names;
    }

}

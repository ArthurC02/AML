using System.Text;
using System.Text.Json;
using Aml.Core.Normalization;

namespace Aml.MatchEval;

internal static partial class LayerScreen
{
    // Each independently sampled background contributes one primary name, including repeated draws.
    internal sealed class ThirdNames
    {
        private readonly Parameters config;
        private readonly List<(Form Form, int Count)> names = [];
        private readonly Dictionary<string, List<int>> postings = new(StringComparer.Ordinal);
        private readonly Dictionary<string, double[]> cache = new(StringComparer.Ordinal);
        private readonly Dictionary<Rune, Rune> glyph = [];
        internal int Size { get; }

        internal ThirdNames(FunnelPopulation training, JsonElement cfg)
        {
            config = Parameters.Read(cfg);
            foreach (var group in config.Near)
            {
                var members = group.EnumerateRunes().ToHashSet();
                var merged = members.Select(x => glyph.GetValueOrDefault(x, x)).ToHashSet();
                members.UnionWith(glyph.Where(x => merged.Contains(x.Value)).Select(x => x.Key).ToArray());
                var first = members.MinBy(x => x.Value);
                foreach (var member in members) glyph[member] = first;
            }
            var own = training.Queries.SelectMany(q => q.Own.Keys).ToHashSet();
            foreach (var (name, count) in training.Profiles.Where(p => !own.Contains(p.ProfileKey))
                .Where(p => p.Names.Count > 0).Select(p => p.Names[0]).Where(NameComparison.IsName).CountBy(n => n))
            {
                var form = MakeForm(name, config);
                var id = names.Count;
                names.Add((form, count));
                Size += count;
                foreach (var key in Keys(form).Distinct())
                {
                    if (!postings.TryGetValue(key, out var hits)) postings.Add(key, hits = []);
                    hits.Add(id);
                }
            }
            if (Size == 0) throw new ArgumentException("Near-name estimates require population backgrounds.");
        }

        private IEnumerable<string> Keys(Form f)
        {
            foreach (var key in f.Exact) yield return "e" + key;
            foreach (var key in f.Readings) yield return "r" + key;
            var runes = f.Key.EnumerateRunes().ToArray();
            yield return "s" + string.Concat(runes.Select(r => glyph.GetValueOrDefault(r, r).ToString()));
            yield return "d" + f.Key;
            for (int i = 0; i < runes.Length; i++)
                yield return "d" + string.Concat(runes.Where((_, j) => i != j));
        }

        internal static void SelfCheck(FunnelPopulation training, JsonElement cfg)
        {
            var index = new ThirdNames(training, cfg);
            var left = MakeForm("QW", index.config);
            var right = MakeForm("WE", index.config);
            if (OneEdit(left.Key, right.Key) || Grade([left], [right], index.config).Grade != 2)
                throw new InvalidDataException("Two neighbouring key substitutions must use the keyboard grade.");
            foreach (string query in training.Queries.SelectMany(q => q.Subject.Names).Where(NameComparison.IsName).Take(12))
            {
                var subject = MakeForm(query, index.config);
                var counts = new int[6];
                foreach (var (name, count) in index.names)
                    counts[Grade([subject], [name], index.config).Grade] += count;
                for (int g = 2; g <= 4; g++)
                {
                    double expected = (counts.Skip(g).Sum() + (6 - g) * 0.5) / (index.Size + 3);
                    if (index.Mass(query, g) != expected) throw new InvalidDataException("Incomplete near-name neighbourhood.");
                }
            }
        }

        internal double Mass(string customer, int grade)
        {
            if (!cache.TryGetValue(customer, out var mass))
            {
                mass = new double[6];
                var form = MakeForm(customer, config);
                var hits = new HashSet<int>();
                foreach (var key in Keys(form))
                    if (postings.TryGetValue(key, out var found)) hits.UnionWith(found);
                foreach (int id in hits)
                {
                    var (other, count) = names[id];
                    int g = Grade([form], [other], config).Grade;
                    mass[g] += count;
                }
                // All closer names fall within a looser grade's neighbourhood.
                for (int g = 4; g >= 2; g--) mass[g] += mass[g + 1];
                cache.Add(customer, mass);
            }
            return (mass[grade] + (6 - grade) * 0.5) / (Size + 3);
        }
    }
}
